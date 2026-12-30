// Keeps a build with REFII_TRIAL_SAVES away from the player's real saves.
//
// How 0.16 keeps saves is ported and not yet tested against real ones. Until it is, the guest's user
// folder is inside a TRIAL FOLDER, which is only ever a folder someone made for it. The folder the
// host states is used when it is in there, and the trial folder itself when it is not:
//
//   REFII_TRIAL_SAVE_ROOT   its absolute path, in the environment
//   <that folder>/.refii-trial-saves   an (empty) file, so a real save folder is never named by
//                                      mistake
//
// Without both, the title does not launch. With REFII_TRIAL_SAVES off, all of this answers "allowed"
// and the host's own folder stands.
#pragma once

#include <filesystem>
#include <string>

namespace refii::saves {

inline constexpr const char* kTrialRootVariable = "REFII_TRIAL_SAVE_ROOT";
inline constexpr const char* kTrialMarkerName = ".refii-trial-saves";

/// The marked trial folder, with every link resolved. False with the reason in `error`.
bool FindTrialRoot(std::filesystem::path& out, std::string& error);

/// Whether this build may write at `path`: inside the trial folder once links are resolved. Every
/// native writer of save data asks first.
bool MayWrite(const std::filesystem::path& path);

}  // namespace refii::saves
