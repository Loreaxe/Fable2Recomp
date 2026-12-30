// A player's config file before the SDK reads it, and what RexNet may do when it cannot be read.
//
// THE RULE: a file that is there and cannot be read never turns RexNet on. The SDK drops the whole
// file at the first bad line, and RexNet's own default is on, so a player's "off" would be lost.
#pragma once

#include <filesystem>
#include <string>
#include <string_view>

#include <rex/result.h>
#include <rex/settings_registry.h>

namespace refii::settings {

/// Brings the two spellings of the RexNet settings in one file together. `rexnet = false` (0.10, and
/// what the launcher writes) and `rexnet.enabled = false` or a `[rexnet]` table (0.16) cannot stand in
/// one TOML file. The old spelling stays, since the launcher reads it. Any "off" wins. Every other line
/// keeps its bytes. The text comes back unchanged when it has one spelling, or a form this does not
/// know (Refii.Launcher.Core.RexNetSpelling is the launcher's copy of the rule).
std::string MergeRexNetSpellings(std::string_view text);

enum class ConfigFile {
  kMissing,  ///< There is none, so every setting has its default.
  kReadable,
  kUnclearSwitch,  ///< Readable, but what it says for RexNet is neither on nor off.
  kBroken,         ///< It is there, and it cannot be read or is no TOML.
};

/// Looks at `file`, and writes it again when it holds both spellings. `problem` says what is wrong
/// when RexNet has to stay off (the last two).
ConfigFile PrepareConfigFile(const std::filesystem::path& file, std::string& problem);

/// Keeps RexNet off until the game ends, whatever is stated elsewhere. A build without RexNet has
/// nothing to keep off.
[[nodiscard]] rex::Result<void> KeepRexNetOff(rex::SettingsRegistry& settings);

}  // namespace refii::settings
