#include "core/loader.h"

#include <charconv>
#include <chrono>
#include <cstdlib>
#include <cstring>
#include <memory>
#include <string>
#include <string_view>
#include <thread>
#include <vector>

#include "core/host_asset_reader.h"
#include "core/loader_core.h"
#include "core/loader_host.h"
#include "core/rex_log.h"

namespace refii::vfs {
namespace {

std::string_view Setting(const char* name) {
  const char* const value = std::getenv(name);
  return value != nullptr ? std::string_view(value) : std::string_view();
}

uint32_t NumberSetting(const char* name, uint32_t otherwise, uint32_t most) {
  const std::string_view text = Setting(name);
  uint32_t value = 0;
  const auto [end, error] = std::from_chars(text.data(), text.data() + text.size(), value);
  if (text.empty()) {
    return otherwise;
  }
  if (error != std::errc{} || end != text.data() + text.size() || value > most) {
    REXLOG_WARN("[loader] {} is '{}', not a number up to {}: {} is used", name, text, most, otherwise);
    return otherwise;
  }
  return value;
}

LoaderKinds ReadKinds() {
  const std::string_view stated = Setting("REFII_LOADER");
  const LoaderKinds kinds{.models = stated == "models" || stated == "all",
                          .textures = stated == "textures" || stated == "all"};
  if (kinds.Any()) {
    REXLOG_INFO("[loader] Godot gives the game its {}", stated == "all" ? "models and textures" : stated);
  } else if (!stated.empty() && stated != "off") {
    REXLOG_WARN("[loader] REFII_LOADER is '{}'; it knows off, models, textures and all", stated);
  }
  return kinds;
}

const LoaderKinds& Kinds() {
  static const LoaderKinds kinds = ReadKinds();
  return kinds;
}

// Never destroyed: guest threads may still call in while the process ends. Godot's going ends its
// thread (StopLoader).
Loader& TheLoader() {
  static Loader* const loader = [] {
    const uint32_t delay = NumberSetting("REFII_LOADER_DELAY", 0u, 10000u);
    Loader::Limits limits;
    limits.at_once_bytes = NumberSetting("REFII_LOADER_AT_ONCE", limits.at_once_bytes / 1024u, 32768u) * 1024u;
    return new Loader(
        Kinds(),
        LoaderSource{.name = [](uint32_t hash) { return HostAssetNameForHash(hash); },
                     .is_override = [](const std::string& path) { return HostAssetIsOverride(path); },
                     .is_download = [](const std::string& path) { return HostAssetIsDownload(path); },
                     .read =
                         [delay](const std::string& path, std::vector<uint8_t>& out) {
                           if (delay != 0u) {
                             std::this_thread::sleep_for(std::chrono::milliseconds(delay));
                           }
                           return ReadHostAsset(path, out);
                         }},
        [](bool warning, const std::string& line) {
          if (warning) {
            REXLOG_WARN("{}", line);
          } else {
            REXLOG_INFO("{}", line);
          }
        },
        limits);
  }();
  return *loader;
}

struct Taken {
  Loader::Bytes file;
  uint32_t offset;
  uint32_t size;
};

}  // namespace

void ResumeLoader() {
  if (Kinds().Any()) {
    TheLoader().Resume();
  }
}

void StopLoader() {
  if (Kinds().Any()) {
    TheLoader().Stop();
  }
}

}  // namespace refii::vfs

extern "C" int32_t refii_loader_on(void) { return refii::vfs::Kinds().Any() ? 1 : 0; }

extern "C" void* refii_loader_take(uint32_t hash, uint32_t offset, uint32_t size, uint32_t whole,
                                   uint32_t held_limit) {
  refii::vfs::Loader::Bytes file = refii::vfs::TheLoader().Take(hash, offset, size, whole, held_limit);
  return file != nullptr ? new refii::vfs::Taken{std::move(file), offset, size} : nullptr;
}

extern "C" int32_t refii_loader_fill(void* taken, uint8_t* out) {
  const std::unique_ptr<refii::vfs::Taken> range(static_cast<refii::vfs::Taken*>(taken));
  if (range == nullptr || out == nullptr) {
    return 0;
  }
  std::memcpy(out, range->file->data() + range->offset, range->size);
  return 1;
}

extern "C" void refii_loader_given(uint32_t file, uint32_t size) {
  refii::vfs::TheLoader().Given(file, size);
}

extern "C" void refii_loader_released(uint32_t file) { refii::vfs::TheLoader().Released(file); }
