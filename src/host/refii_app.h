// refii - ReXGlue Recompiled Project
//
// The title as an app of ReXGlue 0.16 (rex::app::TitleApp), with everything Godot owns taken out
// of the SDK's hands: input, sound, picture, window and the folders.

#pragma once

// NOT generated/refii_init.h. That header is emitted from the player's own game image and
// does not exist on a build machine; the payload's image descriptor arrives through the
// loader instead.
#include "refii_payload/payload.h"

// RefiiGetAppRoot — the install directory the host states, rather than the executable
// folder the SDK would otherwise infer.
#include "refii_host.h"

#include <achievement/achievement_runtime.h>

#include <algorithm>
#include <chrono>
#include <cstdlib>
#include <filesystem>
#include <format>
#include <fstream>
#include <memory>
#include <optional>
#include <span>
#include <string>
#include <string_view>
#include <system_error>
#include <thread>
#include <utility>
#include <vector>

#include <rex/app/title_app.h>
#include <rex/init.h>
#include <rex/cli.h>
#include <rex/kernel/kernel_settings.h>
#include <rex/kernel/module.h>
#include <rex/kernel/object/kernel_thread.h>
#include <rex/kernel/object/module_object.h>
#include <rex/kernel/object/object_table.h>
#include <rex/kernel/recompiled_module.h>
#include <rex/kernel/runtime_settings.h>
#include <rex/kernel/thread_registry.h>
#include <rex/kernel/title_runtime.h>
#include <rex/path_settings.h>
#include <rex/platform/file.h>
#include <rex/platform/process.h>
#include <rex/settings_registry.h>
#include <rex/string/text.h>

// Not installed with the SDK, from its source tree: IUIControl::RunFrame with no wait. The public
// App::RunFrame sleeps up to 16 ms for the next task, inside Godot's own frame.
#include "ui/ui_control.h"

#include "core/config_file.h"
#include "core/coop_transport.h"
#include "core/guide_host.h"
#include "core/locked_settings.h"
#include "core/old_settings.h"
#include "core/rex_log.h"
#include "core/running_title.h"
#include "core/save_guard.h"
#include "core/title_access.h"
#include "core/trial_switches.h"
#include "guest_gpu.h"
#include "host_achievements.h"
#include "host_audio.h"
#include "host_input.h"

namespace {
inline void RefiiEnsureDirectoryExists(const std::filesystem::path &path) {
  if (path.empty()) {
    return;
  }

  std::error_code error;
  std::filesystem::create_directories(path, error);
}

#ifdef REXGLUE_ENABLE_REXNET
/// Built-in `rexnet.toml`, written only when the install has none. Mirrors
/// Fable2/metadata/rexnet.toml; that file carries the reasoning for each value.
inline void RefiiWriteDefaultRexNetConfig(const std::filesystem::path &path) {
  std::error_code ec;
  if (std::filesystem::exists(path, ec)) {
    return;
  }
  std::ofstream out(path, std::ios::binary | std::ios::trunc);
  if (!out.is_open()) {
    return;
  }
  out << R"(# Written by the refii launcher on first launch. A shipped
# Fable2/metadata/rexnet.toml wins and replaces this once it is newer.

[game]
session_model = "private-invite"
# XRNM runs its own reliability; the game plane must stay unreliable.
game_channel = "unreliable"
# 0 = take the id from the XEX header (0x4D5307F1).
advertised_title_id = 0

# Ambient "Connected" tier. The loader defaults this off, so a title that
# wants passive presence has to say so here.
[shard]
enabled = true
cap = 255
surface_as_friends = true
)";
}
#endif

inline void
RefiiEnsureRuntimeDirectories(std::filesystem::path gameBase) {
  if (gameBase.filename() == "game") {
    gameBase = gameBase.parent_path();
  }
  RefiiEnsureDirectoryExists(gameBase);

  // Seed per-title metadata (rexnet.toml, ...) into the runtime, on every launch.
  //
  // Runtime::FindMetadataPath only searches under game_data_root, so an
  // install that never receives these files silently runs with all
  // per-title configuration inactive -- RexNet shard opt-in,
  // advertised_title_id, presence mappings -- and the sole symptom is one
  // warning at startup. That cost a debugging round on 2026-07-21, where a
  // packaged instance and a build-tree instance behaved differently for no
  // visible reason, and again on 2026-10-07 when the zip package turned out
  // never to have had the file: this ran only under packagings since removed.
  const std::filesystem::path runtime_metadata = gameBase / "metadata";
  RefiiEnsureDirectoryExists(runtime_metadata);

  // Shipped in the title's own folder (assets/<title>/metadata); in an exported app that IS the
  // runtime folder, and there is nothing to copy.
  const std::filesystem::path bundled_metadata =
      rex::platform::GetExecutableFolder() / "assets" / gameBase.filename() / "metadata";
  std::error_code ec;
  if (std::filesystem::exists(bundled_metadata, ec) &&
      !std::filesystem::equivalent(bundled_metadata, runtime_metadata, ec)) {
    for (const auto &entry :
         std::filesystem::directory_iterator(bundled_metadata, ec)) {
      if (ec) {
        break;
      }
      std::error_code entry_ec;
      if (!entry.is_regular_file(entry_ec) || entry_ec) {
        continue;
      }
      const std::filesystem::path dst =
          runtime_metadata / entry.path().filename();
      // Copy when absent, and refresh when the shipped copy is newer. These
      // are shipped data rather than user settings (user config lives in
      // the title's config file), so an updated build must not be shadowed by a stale copy
      // left over from a previous install.
      std::error_code stat_ec;
      bool stale = !std::filesystem::exists(dst, stat_ec);
      if (!stale) {
        const auto src_time =
            std::filesystem::last_write_time(entry.path(), stat_ec);
        const auto dst_time = std::filesystem::last_write_time(dst, stat_ec);
        stale = !stat_ec && src_time > dst_time;
      }
      if (stale) {
        std::error_code copy_ec;
        std::filesystem::copy_file(
            entry.path(), dst,
            std::filesystem::copy_options::overwrite_existing, copy_ec);
      }
    }
  }

#ifdef REXGLUE_ENABLE_REXNET
  // A package that shipped no metadata at all still needs the title's config,
  // or ambient shards stay off and nothing forms on the LAN.
  RefiiWriteDefaultRexNetConfig(runtime_metadata / "rexnet.toml");
#endif
}

// The title's XDBF resource — the section named by the title id inside the executable
// module — handed to the achievement seam once, for Godot to parse. The definitions, the
// strings and the icons are all in it; nothing native reads them any more.
inline void RefiiPublishTitleXdbf(rex::kernel::TitleRuntime &title) {
  const std::optional<rex::kernel::X_HANDLE> executable = title.GetModuleRegistry().GetExecutable();
  if (!executable) {
    return;
  }
  const auto module = title.GetObjectTable().Get<rex::kernel::ILoadedModule>(*executable);
  if (!module) {
    return;
  }

  uint32_t resource_data = 0;
  uint32_t resource_size = 0;
  if (rex::kernel::XFAILED(module->GetSection(std::format("{:08X}", module->GetTitleID()), &resource_data,
                                 &resource_size)) ||
      resource_data == 0 || resource_size == 0) {
    return;
  }

  const uint8_t *bytes = refii::GuestSpace()->TranslateVirtual(resource_data);
  refii::achievement::SetTitleXdbf(
      std::span<const uint8_t>(bytes, static_cast<size_t>(resource_size)));
}

/// What the host's launch arguments come to.
struct RefiiLaunch {
  /// The arguments as 0.16 names them, without the program's own name.
  std::vector<std::string> arguments;
  /// Where the host keeps the active profile and the cache. Empty when it does not say.
  refii::settings::SaveFolders folders;
};

/// Set and update paths relative to the game directory.
///
/// The assets layout is: game_directory/game/ and game_directory/update/. Accepts both
/// `<game_root>/` and `<game_root>/game` to keep launch args forgiving.
inline void RefiiResolveGameFolders(std::filesystem::path base, std::filesystem::path &game,
                                    std::filesystem::path &update) {
  if (base.empty()) {
    base = "assets";
  }
  if (base.filename() == "game" || base.filename() == "data") {
    base = base.parent_path();
  }

  if (base.is_relative() && !std::filesystem::exists(base)) {
    for (std::filesystem::path probe :
         {std::filesystem::current_path(),
          rex::platform::GetExecutableFolder()}) {
      bool resolved = false;
      for (int i = 0; i < 8 && !probe.empty(); ++i) {
        const std::filesystem::path candidate = probe / base;
        if (std::filesystem::exists(candidate)) {
          base = candidate;
          resolved = true;
          break;
        }
        const std::filesystem::path parent = probe.parent_path();
        if (parent == probe) {
          break;
        }
        probe = parent;
      }
      if (resolved) {
        break;
      }
    }
  }

  if (base.filename() == "game") {
    base = base.parent_path();
  }
  // A flat game dump (default.xex beside data/) is its own game and update root.
  std::error_code direct_game_error;
  const bool direct_game_root =
      std::filesystem::is_regular_file(base / "default.xex", direct_game_error);
  game = direct_game_root ? base : base / "game";
  if (update.empty()) {
    update = direct_game_root ? base : base / "update";
  }
}

/// The host's arguments in the names of 0.16.
///
/// The host still speaks the flags of the runtime before. 0.16 reads the path flags itself, but it
/// recognises `user_language` and `user_country` only to drop them. The folders are locked
/// (OnConfigure). Everything else goes through as it is: the settings registry knows the old name
/// of each setting that kept its meaning (core/old_settings.h).
inline RefiiLaunch RefiiTranslateArguments(const std::vector<std::string> &given) {
  RefiiLaunch launch;
  std::filesystem::path game;
  std::filesystem::path update;

  for (size_t i = 0; i < given.size(); ++i) {
    const std::string &argument = given[i];
    if (!argument.starts_with("--")) {
      // The one positional the old app took: the game folder.
      if (game.empty()) {
        game = std::filesystem::path(argument);
      }
      continue;
    }
    const size_t equals = argument.find('=');
    const std::string name = argument.substr(2, equals == std::string::npos ? std::string::npos
                                                                            : equals - 2);
    const auto takes = [&](std::string_view wanted) { return name == wanted; };
    const auto value = [&]() -> std::string {
      if (equals != std::string::npos) {
        return argument.substr(equals + 1);
      }
      return i + 1 < given.size() ? given[++i] : std::string();
    };

    if (takes("game_data_root")) {
      game = std::filesystem::path(value());
    } else if (takes("update_data_root")) {
      update = std::filesystem::path(value());
    } else if (takes("user_language")) {
      launch.arguments.push_back("--kernel.user_language=" + value());
    } else if (takes("user_country")) {
      launch.arguments.push_back("--kernel.user_country=" + value());
    } else if (takes("user_data_root")) {
      launch.folders.user_root = std::filesystem::path(value());
    } else if (takes("cache_root")) {
      launch.folders.cache_root = std::filesystem::path(value());
    } else if (takes("content_title_folders")) {
      launch.folders.title_folders = value();
    } else if (takes("dlc_data_root")) {
      launch.folders.dlc_root = std::filesystem::path(value());
    } else {
      launch.arguments.push_back(argument);
      // A value given as its own argument belongs to this name, not to the game folder.
      if (equals == std::string::npos && i + 1 < given.size() && !given[i + 1].starts_with("--")) {
        launch.arguments.push_back(given[++i]);
      }
    }
  }

  // A folder the host does not state comes from the player's config, where 0.16 no longer looks.
  const auto config = refii::settings::ReadFlatSettings(RefiiGetConfigPath());
  for (auto &[folder, name] : {std::pair<std::filesystem::path &, std::string_view>{
                                   game, "game_data_root"},
                               std::pair<std::filesystem::path &, std::string_view>{
                                   update, "update_data_root"}}) {
    if (const auto stated = config.find(name); folder.empty() && stated != config.end()) {
      folder = rex::string::to_path(stated->second);
    }
  }

  std::filesystem::path game_root;
  RefiiResolveGameFolders(game, game_root, update);
  RefiiEnsureDirectoryExists(update);
  RefiiEnsureRuntimeDirectories(game_root);
  launch.arguments.push_back("--title.game_root=" + game_root.string());
  launch.arguments.push_back("--title.update_root=" + update.string());
  return launch;
}

/// The recompiled code of the payload, as the module 0.16 loads it by. One per process: the
/// module loader keeps it past the app.
inline rex::kernel::RecompiledModule &RefiiRecompiledModule() {
  static auto *const module =
      new rex::kernel::RecompiledModule("refii", refii::payload::ImageConfig());
  return *module;
}
} // namespace

class RefiiApp final : public rex::app::TitleApp, public RefiiHostedApp {
public:
  /// `name` is the title's config file without its extension: it names the logs.
  explicit RefiiApp(std::string_view name)
      : rex::app::TitleApp(name, RefiiRecompiledModule()) {}

  /// Here and not in the base, and the runtime's own shutdown with it: when the base's destructor
  /// runs the modules below are gone.
  ~RefiiApp() override {
    Shutdown();
    rex::Shutdown();
  }

  bool Start(const std::vector<std::string> &arguments, std::string &error) override {
#if REFII_TRIAL_SAVES
    std::filesystem::path trial_root;
    if (!refii::saves::FindTrialRoot(trial_root, error)) {
      error = "this build may not touch real saves and has no trial folder: " + error;
      return false;
    }
#endif
    launch_ = RefiiTranslateArguments(arguments);
#if REFII_TRIAL_SAVES
    std::vector<std::string> refused;
    for (auto &[folder, instead] :
         {std::pair<std::filesystem::path &, std::filesystem::path>{launch_.folders.user_root, trial_root},
          // The cache folder also takes the title's redirected writes to its own game folder.
          std::pair<std::filesystem::path &, std::filesystem::path>{launch_.folders.cache_root,
                                                                    trial_root / "cache"}}) {
      if (!refii::saves::MayWrite(folder)) {
        refused.push_back("'" + folder.string() + "' is not in the trial folder, '" +
                          instead.string() + "' is used");
        folder = instead;
      }
    }
#endif
    if (auto started = Init(rex::CLIArgList::Parse(launch_.arguments)); !started) {
      error = "Init: " + started.error().GetDescription();
      return false;
    }
    if (!refii::settings::AreSaveFoldersLocked(REX_SETTINGS())) {
      error = "kernel.single_profile is not on, so an online start would move the saves";
      return false;
    }
    if (auto ports = refii::settings::LockPortsToRexNet(REX_SETTINGS()); !ports) {
      error = "net.open_ports: " + ports.error().GetDescription();
      return false;
    }
    refii::coop::InstallTransport();
    if (rex::app::IsShutdownRequested()) {
      error = "a shutdown was requested before the title launched";
      return false;
    }
#if REFII_TRIAL_SAVES
    for (const std::string &line : refused) {
      REXLOG_ERROR("Refii: {} (REFII_TRIAL_SAVES is on)", line);
    }
    // Read back, not assumed: the folder the kernel is about to write saves into.
    for (const std::filesystem::path &folder :
         {REX_PATHS().user_root.Get(), REX_PATHS().cache_root.Get()}) {
      if (!refii::saves::MayWrite(folder)) {
        error = "the runtime would write to " + folder.string() +
                ", which is not in the trial folder";
        return false;
      }
    }
#endif
#if REFII_CLASSIC_GPU
    // Not known until the title has its graphics driver, or none (GuestGpuModule).
    RefiiVfsSetGuestGpuPresent(-1);
#else
    RefiiVfsSetGuestGpuPresent(0);
#endif
    if (auto launched = LaunchTitle(); !launched) {
      error = "LaunchTitle: " + launched.error().GetDescription();
      return false;
    }
    RefiiPublishTitleXdbf(GetTitleRuntime());
    return true;
  }

  bool Pump(uint32_t wait_ms) override {
    rex::IInterfaceFactory *controls = FindControlFactory();
    auto *ui = controls != nullptr ? controls->Get<rex::ui::IUIControl>() : nullptr;
    return ui != nullptr && ui->RunFrame(wait_ms) && !rex::app::IsShutdownRequested();
  }

  /// Stops the guest's threads within `budget`, serving the UI thread's work meanwhile.
  ///
  /// Unloading the title ends in a wait for every guest thread that has no limit of its own, so a
  /// host that promised a time asks the threads first and unloads only once they are gone. The same
  /// order the SDK goes in: ask, then after its grace period (runtime.terminate_timeout_ms) throw a
  /// stop into recompiled code that never reaches a wait.
  bool StopGuest(std::chrono::milliseconds budget, std::string &still_running) override {
    rex::app::RequestShutdown(0);
    rex::kernel::TitleRuntime &title = GetTitleRuntime();
    if (!title.IsLoaded()) {
      return true;
    }

    const auto started = std::chrono::steady_clock::now();
    const auto grace =
        std::chrono::milliseconds(title.GetRuntimeSettings().terminate_timeout_ms.Get());
    for (;;) {
      const auto elapsed = std::chrono::steady_clock::now() - started;
      still_running.clear();
      // Asked again on every pass: a thread may have started another since the last one.
      for (auto &thread : title.GetThreadRegistry().All()) {
        if (!thread->IsGuestThread() || !thread->IsRunning()) {
          continue;
        }
        thread->RequestStop();
        while (thread->GetSuspendCount() > 0 && thread->Resume() == rex::kernel::X_STATUS_SUCCESS) {
        }
        if (elapsed >= grace) {
          thread->ForceStop();
        }
        still_running += (still_running.empty() ? "" : ", ") + thread->GetName();
      }
      if (still_running.empty()) {
        return true;
      }
      if (elapsed >= budget) {
        return false;
      }
      Pump(0);
      std::this_thread::sleep_for(std::chrono::milliseconds(5));
    }
  }

  int Close() override { return Shutdown(); }

protected:
  rex::AppSysRequirements GetRequirements() const override {
    // Godot draws, unless the title's config names a driver for the guest's own GPU (OnConfigure).
    // One that does not start leaves the title to Godot. Sound and input are modules of ours
    // (OnRegisterModules), which need none of the SDK's drivers.
    rex::AppSysRequirements needs;
#if REFII_CLASSIC_GPU
    needs.graphics_family = rex::GraphicsFamily::kXenos;
    needs.graphics_optional = true;
#else
    needs.graphics_family = rex::GraphicsFamily::kNone;
#endif
    needs.audio = false;
    needs.input = false;
    needs.ui = false;
    return needs;
  }

  rex::Result<void> OnConfigure(rex::SettingsRegistry &settings) override {
    using rex::SettingLayer;
    // WHAT THE HOST STATED WINS. Hosted by Godot, the executable folder is Godot's directory: the
    // SDK's defaults put the config, the saves and the cache beside whatever binary is hosting us,
    // which in a dev tree is the user's Godot install. The launcher writes the running title's
    // config at the app root and the guest has to read that same file — the host states it whole,
    // because its name is the title's and this runtime serves every title.
    std::vector<std::pair<std::string_view, std::filesystem::path>> folders;
    if (const std::filesystem::path &config = RefiiGetConfigPath(); !config.empty()) {
      RefiiEnsureDirectoryExists(config.parent_path());
      folders.emplace_back("app.config_file", config);
    }
    if (const std::filesystem::path &root = RefiiGetAppRoot(); !root.empty()) {
      folders.emplace_back("app.root", root);
      folders.emplace_back("app.cache_root", root / "cache");
    }
    if (const std::filesystem::path &logs = RefiiGetLogDirectory(); !logs.empty()) {
      folders.emplace_back("app.log_root", logs);
    }
    for (const auto &[name, folder] : folders) {
      if (auto set = settings.SetText(SettingLayer::kTitle, name, folder.string()); !set) {
        return set;
      }
    }

    // A file that is there and cannot be read is dropped whole, and RexNet's default is on. The
    // player may have turned it off in that file, so it stays off.
    std::string problem;
    const refii::settings::ConfigFile file =
        refii::settings::PrepareConfigFile(RefiiGetConfigPath(), problem);
    if (file == refii::settings::ConfigFile::kBroken ||
        file == refii::settings::ConfigFile::kUnclearSwitch) {
      REXLOG_ERROR("Refii: RexNet stays OFF for this start. '{}': {}{}", RefiiGetConfigPath().string(),
                   problem,
                   file == refii::settings::ConfigFile::kBroken ? ". None of its settings are used" : "");
      if (auto off = refii::settings::KeepRexNetOff(settings); !off) {
        return off;
      }
    }

    // The player's file still has the names of 0.10; the SDK reads it after this call.
    if (auto carried = refii::settings::CarryOverOldSettings(settings, RefiiGetConfigPath());
        !carried) {
      return carried;
    }

    // THE SAVES: nothing the config file or the environment says moves them.
    if (auto locked = refii::settings::LockSaveFolders(settings, launch_.folders); !locked) {
      return locked;
    }

    if (auto more = refii::settings::GiveTheTitleMoreMemory(settings); !more) {
      return more;
    }

#if REFII_CLASSIC_GPU
    // THE GUEST'S OWN GPU, off unless the config, the environment or the command line says
    // otherwise. It has no window here: its finished frames are kept for the host to read. The game
    // reads a few of its own render targets (the exposure among them) back on the CPU.
    for (const auto &[name, value] : std::vector<std::pair<std::string_view, std::string_view>>{
             {"gpu.driver", "none"},
             {"gpu.offscreen", "true"},
             {"gpu.xenos.readback_resolve", "fast"}}) {
      if (auto set = settings.SetText(SettingLayer::kTitle, name, value); !set) {
        return set;
      }
    }
    if (auto off = refii::settings::KeepInterlockPathOff(settings); !off) {
      return off;
    }
#endif

    // The hosted guest opens no window and shows no dialog of its own.
    return settings.SetText(SettingLayer::kLock, "ui.driver", "none");
  }

  void OnModules(std::vector<std::string> &modules) override {
    // Embedded, the HOST owns input and audio.
    //
    // Input: Godot reads the real device and the guest is served a snapshot.
    //
    // Audio, for a reason beyond tidiness: the guest's audio clock is the output device's
    // CONSUMPTION rate. One credit per frame consumed wakes the audio worker, which re-enters the
    // guest's render-driver callback, which mixes the next frame. Handing that credit to Godot
    // makes Godot the clock, which is the whole point.
    std::erase(modules, "rexhid");
    std::erase(modules, "rexapu");
  }

  void OnRegisterModules(std::vector<rex::IModule *> &modules) override {
    modules.push_back(&input_);
    modules.push_back(&audio_);
#if REFII_CLASSIC_GPU
    modules.push_back(&guest_gpu_);
#endif
  }

  rex::Result<void> OnTitleLaunch(rex::kernel::TitleRuntime &title) override {
    title.GetAchievementManager().SetStore(&achievements_);
    title.GetGuide().SetHost(&refii::GuideHostForLaunch());
    refii::SetRunningTitle(&title);
    return rex::app::TitleApp::OnTitleLaunch(title);
  }

  void OnTitleUnload(rex::kernel::TitleRuntime &title) override {
    refii::SetRunningTitle(nullptr);
    rex::app::TitleApp::OnTitleUnload(title);
  }

  rex::platform::CrashReporterOptions GetCrashOptions() override {
    return {.app_name = std::string(GetName()), .show_dialog = false};
  }

private:
  refii::host::HostInputModule input_;
  refii::host::HostAudioModule audio_;
#if REFII_CLASSIC_GPU
  refii::host::GuestGpuModule guest_gpu_;
#endif
  refii::host::HostAchievementStore achievements_;
  RefiiLaunch launch_;
};
