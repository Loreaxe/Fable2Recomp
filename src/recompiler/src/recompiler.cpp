// refii - the ReXGlue code generator as a library. See the header.
#include <refii_recompiler/recompiler.h>

#include <atomic>
#include <chrono>
#include <cstring>
#include <exception>
#include <filesystem>
#include <memory>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

#include <format>
#include <mutex>

#include <rex/logging/log_category.h>
#include <rex/logging/logger.h>
#include <rex/path_settings.h>
#include <rex/result.h>
#include <rex/utility.h>
#include <rex/version.h>

// Not installed with the SDK: its generator is a static library with its headers in the source
// tree.
#include "codegen/manifest.h"
#include "codegen/progress_reporter.h"
#include "codegen/project_recompiler.h"
#include "codegen/tool_runtime.h"

namespace {

namespace fs = std::filesystem;

// Thrown out of the generator when the callback asks for a stop, and only from a progress event:
// those are raised between the phases on the thread that called codegen, never on one of the
// threads that write the function bodies. Unwinding there leaves nothing but partial output
// files, which the caller deletes.
struct StopRequested {};

// The caller's callback, called by one thread at a time: log lines also come from the threads that
// write the function bodies.
class Callback {
 public:
  Callback(refii_recompiler_progress_fn progress, void* user) : progress_(progress), user_(user) {}

  void Call(int32_t event, const std::string& detail, int32_t index, int32_t total) {
    std::lock_guard lock(mutex_);
    if (progress_ && progress_(user_, event, detail.c_str(), index, total) != 0) {
      stop_requested_.store(true);
    }
  }

  bool StopWanted() const { return stop_requested_.load(); }
  explicit operator bool() const { return progress_ != nullptr; }

 private:
  refii_recompiler_progress_fn progress_;
  void* user_;
  std::mutex mutex_;
  std::atomic<bool> stop_requested_{false};
};

// Forwards the SDK's progress interface to the C callback. Every call arrives on the
// thread that drives the generator, which is the thread that called codegen.
class CallbackReporter final : public rex::codegen::IProgressReporter {
 public:
  explicit CallbackReporter(Callback& callback) : callback_(callback) {}

  void BinaryLoaded(const rex::codegen::BinaryIdentity& info) override {
    Emit(REFII_RECOMPILER_EVENT_BINARY,
         std::format("{} title={:08X} v{}.{}.{}.{}", info.name, info.title_id,
                     info.version_major, info.version_minor, info.version_build,
                     info.version_qfe),
         0, 0);
  }

  void ModuleStarted(std::string_view name, std::size_t index, std::size_t total) override {
    Emit(REFII_RECOMPILER_EVENT_MODULE_STARTED, std::string(name), static_cast<int32_t>(index),
         static_cast<int32_t>(total));
  }

  void ModulePhaseStarted(std::string_view name) override {
    Emit(REFII_RECOMPILER_EVENT_PHASE, std::string(name), 0, 0);
  }

  void ModuleFinished(std::chrono::milliseconds elapsed) override {
    Emit(REFII_RECOMPILER_EVENT_MODULE_FINISHED, std::string(),
         static_cast<int32_t>(elapsed.count()), 0);
  }

  void ProjectPhaseStarted(std::string_view name) override {
    Emit(REFII_RECOMPILER_EVENT_PROJECT_PHASE, std::string(name), 0, 0);
  }

  void ProjectPhaseFinished() override {
    Emit(REFII_RECOMPILER_EVENT_PROJECT_PHASE_FINISHED, std::string(), 0, 0);
  }

  void Emit(int32_t event, const std::string& detail, int32_t index, int32_t total) {
    callback_.Call(event, detail, index, total);
    // A stop asked for from a log line is picked up here, at the next event the generator
    // can be unwound from.
    if (callback_.StopWanted()) {
      throw StopRequested{};
    }
  }

 private:
  Callback& callback_;
};

// The generator's log lines, delivered through the same callback for the length of one run.
class CallbackSink final : public rex::log::ILogSink {
 public:
  explicit CallbackSink(Callback& callback) : callback_(callback) {}

  void Write(const rex::log::Message& message) override {
    if (message.level < rex::log::Level::kInfo) {
      return;
    }
    // NOT THROWN FROM HERE: a stop asked for on a log line is recorded and raised at the next
    // event.
    callback_.Call(REFII_RECOMPILER_EVENT_LOG,
                   std::format("[{}] [{}] {}", LevelName(message.level), message.category,
                               message.text),
                   0, 0);
  }

  void Flush() override {}

 private:
  static std::string_view LevelName(rex::log::Level level) {
    switch (level) {
      case rex::log::Level::kInfo:
        return "info";
      case rex::log::Level::kWarn:
        return "warning";
      case rex::log::Level::kError:
        return "error";
      default:
        return "critical";
    }
  }

  Callback& callback_;
};

// The generator reads the game through a runtime of its own, and 0.16 opens one only for an app.
// The app exists for the length of one run, in the launcher's process and before the guest's: it
// ends its settings and logging sessions with it, so the guest's app starts from nothing.
//
// One app at a time is the SDK's rule. A run while a guest is up fails in Start.
class RecompilerApp final : public rex::codegen::ToolApp {
 public:
  explicit RecompilerApp(const fs::path& root) : ToolApp("refii_recompiler", root) {}

 protected:
  rex::Result<void> OnConfigure(rex::SettingsRegistry& settings) override {
    if (auto base = ToolApp::OnConfigure(settings); !base) {
      return base;
    }
    using rex::SettingLayer;
    // The lines go to the callback alone, and nothing is written beside the player's game.
    for (const auto& [name, value] : {std::pair<std::string_view, std::string_view>{"log.file", "false"},
                                      {"log.console", "false"},
                                      {"app.user_root", "{app.root}/refii_recompiler_user"}}) {
      if (auto set = settings.SetText(SettingLayer::kLock, name, value); !set) {
        return set;
      }
    }
    return rex::Ok();
  }
};

void WriteError(char* error, size_t capacity, std::string_view message) {
  if (!error || capacity == 0) {
    return;
  }
  size_t length = message.size() < capacity - 1 ? message.size() : capacity - 1;
  std::memcpy(error, message.data(), length);
  error[length] = '\0';
}

// The body of `rexglue --force codegen <manifest>`: the manifest check, the load, the
// run and the summary line, minus the terminal.
rex::Result<void> Codegen(const fs::path& manifest_path, CallbackReporter& reporter,
                          RecompilerApp& app) {
  if (!rex::codegen::ManifestConfig::IsManifest(manifest_path)) {
    return rex::Err<void>(rex::ErrorCategory::kConfig,
                          std::format("{} is not a manifest: no [project] section",
                                      manifest_path.generic_string()));
  }

  auto manifest = rex::codegen::ManifestConfig::Load(manifest_path);
  if (!manifest) {
    return rex::Err<void>(rex::ErrorCategory::kConfig,
                          std::format("Failed to load manifest {}",
                                      manifest_path.generic_string()));
  }

  rex::codegen::ProjectRecompiler recompiler(std::move(*manifest));
  rex::codegen::ProjectRecompilerOptions options{
      // --force: the install-time build is always a clean build into an empty directory,
      // and a generator that stops to ask about existing files has nobody to ask.
      .force = true,
      .reporter = &reporter,
      // The launcher deleted the output directory before calling; there is no stamp to
      // honour and a stale one must not skip the run.
      .ignore_stamp = true,
      // Same spelling the CLI folds into its fingerprint.
      .sdk_version = REXGLUE_VERSION_FLOOR "-" REXGLUE_VERSION_CHANNEL,
      .tools = &app,
  };

  auto result = recompiler.Run(options);
  if (!result) {
    return result;
  }

  REXLOG_INFO("Codegen summary: {} written, {} unchanged, {} deleted, {} module(s) up to date",
              recompiler.GetWrittenFiles().size(), recompiler.GetUnchangedFiles().size(),
              recompiler.GetDeletedFiles().size(), recompiler.GetSkippedModules().size());
  return rex::Ok();
}

}  // namespace

extern "C" {

REFII_RECOMPILER_EXPORT int32_t refii_recompiler_v1_abi_version(void) {
  return REFII_RECOMPILER_ABI_VERSION;
}

REFII_RECOMPILER_EXPORT const char* refii_recompiler_v1_sdk_version(void) {
  return REXGLUE_VERSION_STRING;
}

REFII_RECOMPILER_EXPORT int32_t refii_recompiler_v1_codegen(const char* manifest_path,
                                                            refii_recompiler_progress_fn progress,
                                                            void* user, char* error,
                                                            size_t error_capacity) {
  if (!manifest_path || !*manifest_path) {
    WriteError(error, error_capacity, "no manifest path was given");
    return REFII_RECOMPILER_FAILED;
  }

  // Exceptions stop here. The caller is managed code reached through P/Invoke, and a C++
  // exception crossing that boundary is a process abort with no message.
  try {
    const fs::path manifest = fs::absolute(fs::path(manifest_path));
    Callback callback(progress, user);
    CallbackSink sink(callback);
    CallbackReporter reporter(callback);

    RecompilerApp app(manifest.parent_path());
    rex::ScopeGuard capture;
    if (callback) {
      capture = REX_LOGGER().AddSink(sink);
    }

    auto result = Codegen(manifest, reporter, app);
    if (!result) {
      WriteError(error, error_capacity, result.error().GetDescription());
      return REFII_RECOMPILER_FAILED;
    }
    return REFII_RECOMPILER_OK;
  } catch (const StopRequested&) {
    WriteError(error, error_capacity, "stopped");
    return REFII_RECOMPILER_STOPPED;
  } catch (const std::exception& exception) {
    WriteError(error, error_capacity, exception.what());
    return REFII_RECOMPILER_FAILED;
  } catch (...) {
    WriteError(error, error_capacity, "the generator raised an unknown exception");
    return REFII_RECOMPILER_FAILED;
  }
}

}  // extern "C"
