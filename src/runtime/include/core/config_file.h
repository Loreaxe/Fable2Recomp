// What a start does with a player's config file that cannot be read.
#pragma once

#include <filesystem>

namespace refii::settings {

/// Keeps RexNet off for this start when `file` (refii.toml, refiii.toml) is there and cannot be read,
/// and logs the line at fault. The SDK drops the whole file at the first bad line, and RexNet's own
/// default is on, so a player's "off" would be lost and the ports would open. No file is no fault: the
/// defaults stand. Call it after the SDK has loaded the file and before the title starts. The file is
/// only read. True when it was at fault.
bool KeepRexNetOffIfUnreadable(const std::filesystem::path& file);

}  // namespace refii::settings
