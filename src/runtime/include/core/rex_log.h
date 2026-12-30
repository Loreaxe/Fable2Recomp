// The log macros of our own code: REXLOG_DEBUG, REXLOG_INFO, REXLOG_WARN and REXLOG_ERROR.
//
// Include this and never <rex/logging/log_category.h>. In the host libraries the macros are the
// SDK's own. In the payload (REFII_PAYLOAD_LOG_BRIDGE: a title's hooks and the generated code)
// they format here and hand the finished text to the host through C. The payload is compiled on
// the player's machine, on Windows by a compiler with another C++ ABI, so a rex::log::LogCategory
// and a std::format_args must not cross.
//
// The SDK header is included first either way, so that a later include of it (every rex/ppc header
// brings it in) cannot put the SDK's macros back.
#pragma once

#include <cstddef>
#include <cstdint>
#include <exception>
#include <format>
#include <string>
#include <utility>

#include <rex/logging/log_category.h>

#if defined(REFII_PAYLOAD_LOG_BRIDGE)

extern "C" {
/// Levels are the numbers of rex::log::Level.
int32_t refii_bridge_log_should(int32_t level);
void refii_bridge_log_write(int32_t level, const char* message, size_t length);
}

namespace refii::log {

template <typename... Args>
void WriteFormatted(::rex::log::Level level, std::format_string<Args...> text,
                    Args&&... args) noexcept {
  try {
    const std::string message = std::format(text, std::forward<Args>(args)...);
    refii_bridge_log_write(static_cast<int32_t>(level), message.data(), message.size());
  } catch (const std::exception& error) {
    const char* what = error.what();
    refii_bridge_log_write(static_cast<int32_t>(::rex::log::Level::kError), what,
                           std::char_traits<char>::length(what));
  }
}

}  // namespace refii::log

#define REFII_LOG_DETAIL_WRITE(level, fmt, ...)                               \
  do {                                                                        \
    if (refii_bridge_log_should(static_cast<int32_t>(level))) {               \
      ::refii::log::WriteFormatted((level), fmt __VA_OPT__(, ) __VA_ARGS__);  \
    }                                                                         \
  } while (0)

#undef REXLOG_DEBUG
#undef REXLOG_INFO
#undef REXLOG_WARN
#undef REXLOG_ERROR
#define REXLOG_DEBUG(fmt, ...) \
  REFII_LOG_DETAIL_WRITE(::rex::log::Level::kDebug, fmt __VA_OPT__(, ) __VA_ARGS__)
#define REXLOG_INFO(fmt, ...) \
  REFII_LOG_DETAIL_WRITE(::rex::log::Level::kInfo, fmt __VA_OPT__(, ) __VA_ARGS__)
#define REXLOG_WARN(fmt, ...) \
  REFII_LOG_DETAIL_WRITE(::rex::log::Level::kWarn, fmt __VA_OPT__(, ) __VA_ARGS__)
#define REXLOG_ERROR(fmt, ...) \
  REFII_LOG_DETAIL_WRITE(::rex::log::Level::kError, fmt __VA_OPT__(, ) __VA_ARGS__)

#endif  // REFII_PAYLOAD_LOG_BRIDGE
