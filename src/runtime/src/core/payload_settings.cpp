// The settings a title's payload reads. They are the host's: the payload is compiled on the
// player's machine and must not reach the SDK's C++ registry, so it asks here through C.
//
// In ReXGlue 0.10 the payload defined these itself and a pair of C callbacks carried them into
// the registry.

#include "core/rex_payload_bridge.h"
#include "core/setting_registration.h"

namespace {

class LanguageSettings final : public rex::SettingOwner {
 public:
  LanguageSettings() : rex::SettingOwner("language") {}

  REX_SETTING(bool, over_profile, false,
              "Start in the console's language even when the profile stores another. Stated by the host.");
};

class LuaSettings final : public rex::SettingOwner {
 public:
  LuaSettings() : rex::SettingOwner("lua") {}

  REX_SETTING(bool, trace_script_loads, false, "Log script source paths at the Lua file-load choke point.");
};

LanguageSettings& Language() { return refii::settings::Registered<LanguageSettings>(); }
LuaSettings& Lua() { return refii::settings::Registered<LuaSettings>(); }

// Registered at load, so the registry lists them before anything reads one.
[[maybe_unused]] const bool g_registered = (Language(), Lua(), true);

}  // namespace

extern "C" int32_t refii_bridge_setting_language_over_profile(void) {
  return Language().over_profile.Get() ? 1 : 0;
}

extern "C" int32_t refii_bridge_setting_lua_trace_script_loads(void) {
  return Lua().trace_script_loads.Get() ? 1 : 0;
}
