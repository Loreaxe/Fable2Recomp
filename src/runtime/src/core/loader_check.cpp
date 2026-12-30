#include "core/loader_check.h"

#include <cstdlib>
#include <string>
#include <string_view>

#include "core/host_asset_reader.h"
#include "core/loader_check_core.h"
#include "core/loader_check_host.h"
#include "core/rex_log.h"

namespace refii::vfs {
namespace {

int32_t ReadMode() {
  const char* const value = std::getenv("REFII_LOADER_CHECK");
  const std::string_view stated = value != nullptr ? value : "";
  if (stated == "count") {
    return REFII_LOADER_CHECK_COUNT;
  }
  if (stated == "compare") {
    return REFII_LOADER_CHECK_COMPARE;
  }
  if (!stated.empty() && stated != "off") {
    REXLOG_WARN("[loader-check] REFII_LOADER_CHECK is '{}'; it knows off, count and compare", stated);
  }
  return REFII_LOADER_CHECK_OFF;
}

// Never destroyed: guest threads may still call in while the process ends. Godot's going ends its
// thread (StopLoaderCheck).
LoaderCheck& Check() {
  static LoaderCheck* const check = new LoaderCheck(
      refii_loader_check_mode() == REFII_LOADER_CHECK_COMPARE,
      LoaderCheckSource{
          .name = [](uint32_t hash) { return HostAssetNameForHash(hash); },
          .is_override = [](const std::string& path) { return HostAssetIsOverride(path); },
          .size = [](const std::string& path, uint32_t& size) { return HostAssetSize(path, size); },
          .read =
              [](const std::string& path, uint8_t* out, uint32_t count, uint32_t& written) {
                return refii_bridge_read_host_asset(path.data(), path.size(), out, count, &written) != 0;
              }},
      [](bool warning, const std::string& line) {
        if (warning) {
          REXLOG_WARN("{}", line);
        } else {
          REXLOG_INFO("{}", line);
        }
      },
      LoaderCheck::Limits{});
  return *check;
}

}  // namespace

void ResumeLoaderCheck() {
  if (refii_loader_check_mode() != REFII_LOADER_CHECK_OFF) {
    Check().Resume();
  }
}

void StopLoaderCheck() {
  if (refii_loader_check_mode() != REFII_LOADER_CHECK_OFF) {
    Check().Stop();
  }
}

}  // namespace refii::vfs

extern "C" int32_t refii_loader_check_mode(void) {
  static const int32_t mode = refii::vfs::ReadMode();
  return mode;
}

extern "C" void refii_loader_check_opened(uint32_t request, uint32_t hash, uint32_t offset, uint32_t size,
                                          uint32_t caller, int32_t queued) {
  refii::vfs::Check().Opened(request, hash, offset, size, caller, queued != 0);
}

extern "C" void refii_loader_check_created(uint32_t request) { refii::vfs::Check().Created(request); }

extern "C" void refii_loader_check_submitted(int32_t by_hash) {
  refii::vfs::Check().Submitted(by_hash != 0);
}

extern "C" void refii_loader_check_waited(uint32_t request, uint64_t nanoseconds) {
  refii::vfs::Check().Waited(request, nanoseconds);
}

extern "C" int32_t refii_loader_check_wants_bytes(uint32_t request) {
  return refii::vfs::Check().WantsBytes(request) ? 1 : 0;
}

extern "C" void refii_loader_check_bytes(uint32_t request, const void* bytes, uint32_t size) {
  refii::vfs::Check().Bytes(request, bytes, size);
}
