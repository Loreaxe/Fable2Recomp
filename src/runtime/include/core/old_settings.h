// A player's config file from the time of ReXGlue 0.10.
//
// 0.16 gave every setting a new name. The SDK still knows part of the old ones, the settings of our
// own libraries keep theirs (core/setting_registration.h), and this file has the rest. The launcher
// goes on writing the old names, and the file itself is never changed.
#pragma once

#include <filesystem>
#include <map>
#include <string>
#include <string_view>

#include <rex/result.h>
#include <rex/settings_registry.h>

namespace refii::settings {

/// The `name = value` lines above the first table of a config file, strings without their quotes.
/// Only what the launcher writes: no arrays, no strings over several lines.
std::map<std::string, std::string, std::less<>> ReadFlatSettings(std::string_view text);

/// The same from a file. Empty when it cannot be read.
std::map<std::string, std::string, std::less<>> ReadFlatSettings(const std::filesystem::path& file);

/// Makes the old names in `file` work. Called before the SDK reads that file. Names with one new
/// setting are left to the SDK's own table of old names; the ones that became something else are
/// set here, as if the file said so:
///
/// - `resolution_scale` sets both axes, and wins over the two single ones, as before.
/// - `log_file` is a path: the SDK takes it apart into a folder and a name.
/// - `log_max_files` and `log_max_file_size_mb` become the space old logs may take.
/// - `gpu_plugin` becomes the choice of a graphics driver.
///
/// With or without a file, each line of the log is written out at once, as 0.10 did.
[[nodiscard]] rex::Result<void> CarryOverOldSettings(rex::SettingsRegistry& settings,
                                                     const std::filesystem::path& file);

}  // namespace refii::settings
