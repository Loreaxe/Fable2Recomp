// refii — the host side of the payload's log bridge (core/rex_log.h).
//
// The payload formats its own text and hands over a finished UTF-8 string, so one log file and
// one set of level filters serve both sides and only C crosses.

#include "core/rex_log.h"

#include <cstddef>
#include <cstdint>
#include <string_view>

extern "C" int32_t refii_bridge_log_should(int32_t level) {
  return ::rex::log::core.IsEnabled(static_cast<::rex::log::Level>(level)) ? 1 : 0;
}

extern "C" void refii_bridge_log_write(int32_t level, const char* message, size_t length) {
  if (message == nullptr) {
    return;
  }
  // As text, never as a format string: a message containing braces must not be parsed again.
  ::rex::log::detail::Write(::rex::log::core, static_cast<::rex::log::Level>(level),
                            std::string_view(message, length));
}
