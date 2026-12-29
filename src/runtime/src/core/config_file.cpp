#include "core/config_file.h"

#include <string>
#include <system_error>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <toml++/toml.hpp>

namespace refii::settings {

bool KeepRexNetOffIfUnreadable(const std::filesystem::path& file) {
  std::error_code error;
  if (file.empty() || std::filesystem::status(file, error).type() == std::filesystem::file_type::not_found) {
    return false;
  }
  try {
    // The call rex::cvar::LoadConfig makes, so that both judge the file alike.
    (void)toml::parse_file(file.string());
    return false;
  } catch (const toml::parse_error& fault) {
    // Line 0: the file could not be opened.
    const auto line = fault.source().begin.line;
    const std::string where = line != 0 ? " at line " + std::to_string(line) : std::string();
    // The parser's own words come last: they may hold a line break.
    REXLOG_ERROR("Refii: RexNet stays OFF for this start, and no setting of '{}' is used. It cannot be read{}: {}",
                 file.string(), where, fault.description());
  }
  // As a runtime value, which no environment variable or launch flag outranks. A build without RexNet
  // has no such setting and nothing to keep off.
  if (rex::cvar::GetFlagInfo("rexnet") != nullptr && !rex::cvar::SetFlagByName("rexnet", "false")) {
    REXLOG_ERROR("Refii: RexNet could not be turned off");
  }
  return true;
}

}  // namespace refii::settings
