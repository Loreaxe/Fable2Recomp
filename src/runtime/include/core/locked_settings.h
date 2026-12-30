// The settings nobody may change while our game runs: not the config file, not the environment, not
// the command line, not the console.
#pragma once

#include <filesystem>
#include <string>

#include <rex/result.h>
#include <rex/settings_registry.h>

namespace refii::settings {

/// Where the host keeps the player's files. An empty one is left to the SDK.
struct SaveFolders {
  /// The active profile's folder, with each title's folder in it.
  std::filesystem::path user_root;
  std::filesystem::path cache_root;
  /// Each title's folder in the profile, and the running title's extracted downloaded content.
  std::string title_folders;
  std::filesystem::path dlc_root;
};

/// Locks the folders, and `kernel.single_profile` with them. Called before the title is loaded.
///
/// WITHOUT kernel.single_profile THE SAVES LIE IN A FOLDER NAMED AFTER THE PLAYER'S XUID. RexNet signs
/// the player in under an XUID of their own, so the first online start would look into another folder,
/// and the player would find no saves.
[[nodiscard]] rex::Result<void> LockSaveFolders(rex::SettingsRegistry& settings,
                                                const SaveFolders& folders);

/// Read back, once every setting has its owner: true when the saves cannot move with the XUID. The
/// game does not start otherwise.
[[nodiscard]] bool AreSaveFoldersLocked(const rex::SettingsRegistry& settings);

/// `rexnet.enabled` is the player's one switch for playing online. It decides about the title's ports,
/// open when it is on and closed when it is off, whatever the config file says about `net.open_ports`.
/// Closed ports also keep the title from reaching another machine itself. Both stay as they are until
/// the game ends. Called once the settings are read, before the title is loaded. A build without
/// RexNet has no such switch, and its ports are closed.
[[nodiscard]] rex::Result<void> LockPortsToRexNet(rex::SettingsRegistry& settings);

}  // namespace refii::settings
