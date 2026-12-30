#include "core/locked_settings.h"

#include "core/rex_log.h"

#include <string_view>
#include <utility>

namespace refii::settings {
namespace {

constexpr std::string_view kSingleProfile = "kernel.single_profile";
constexpr std::string_view kOnline = "rexnet.enabled";
constexpr std::string_view kOpenPorts = "net.open_ports";
constexpr std::string_view kReadback = "gpu.xenos.readback_resolve";
constexpr std::string_view kInterlockPath = "gpu.xenos.allow_interlock_path";
constexpr std::string_view kTitleMemory = "runtime.title_memory_mb";

}  // namespace

rex::Result<void> LockSaveFolders(rex::SettingsRegistry& settings, const SaveFolders& folders) {
  using rex::SettingLayer;
  if (auto set = settings.SetText(SettingLayer::kLock, kSingleProfile, "true"); !set) {
    return set;
  }
  for (const auto& [name, stated] : {
           std::pair<std::string_view, std::string>{"app.user_root", folders.user_root.string()},
           std::pair<std::string_view, std::string>{"app.cache_root", folders.cache_root.string()},
           std::pair<std::string_view, std::string>{"kernel.content_title_folders",
                                                    folders.title_folders},
           std::pair<std::string_view, std::string>{"kernel.dlc_root", folders.dlc_root.string()}}) {
    if (stated.empty()) {
      continue;
    }
    if (auto set = settings.SetText(SettingLayer::kLock, name, stated); !set) {
      return set;
    }
  }
  return {};
}

bool AreSaveFoldersLocked(const rex::SettingsRegistry& settings) {
  const auto single_profile = settings.Find(kSingleProfile);
  return single_profile.has_value() && (*single_profile)->GetText() == "true" &&
         (*single_profile)->GetLayer() == rex::SettingLayer::kLock;
}

rex::Result<void> LockPortsToRexNet(rex::SettingsRegistry& settings) {
  using rex::SettingLayer;
  const auto online = settings.Find(kOnline);
  const std::string open = online.has_value() ? (*online)->GetText() : std::string("false");
  // A lock is set once: a config file that cannot be read has already locked it off (config_file.h).
  if (online.has_value() && (*online)->GetLayer() != SettingLayer::kLock) {
    if (auto set = settings.SetText(SettingLayer::kLock, kOnline, open); !set) {
      return set;
    }
  }
  return settings.SetText(SettingLayer::kLock, kOpenPorts, open);
}

rex::Result<void> KeepReadbackOn(rex::SettingsRegistry& settings) {
  const auto readback = settings.Find(kReadback);
  if (!readback.has_value() || (*readback)->GetText() != "none") {
    return {};
  }
  REXLOG_WARN("Refii: {} is \"fast\", \"none\" would change the game's own brightness", kReadback);
  return settings.SetText(rex::SettingLayer::kLock, kReadback, "fast");
}

rex::Result<void> KeepInterlockPathOff(rex::SettingsRegistry& settings) {
  return settings.SetText(rex::SettingLayer::kLock, kInterlockPath, "false");
}

rex::Result<void> GiveTheTitleMoreMemory(rex::SettingsRegistry& settings) {
  return settings.SetText(rex::SettingLayer::kTitle, kTitleMemory, "768");
}

bool IsXenosDriverLoaded(const rex::SettingsRegistry& settings) {
  return settings.Find(kReadback).has_value();
}

}  // namespace refii::settings
