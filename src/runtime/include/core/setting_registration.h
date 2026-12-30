// Registers one of our setting owners with the SDK's registry when its library loads.
//
// ReXGlue 0.10 settings were named by one word (`vfs_trace_vfs`); 0.16 names them `scope.name`
// (`vfs.trace_vfs`). RegisterSettings adds the old word as another name for each setting of the
// owner, so a player's config file, command line and environment keep working: the old word is
// the scope and the name joined by an underscore, which is also the 0.16 environment name.
#pragma once

#include <string>

#include <rex/setting.h>
#include <rex/settings_registry.h>

#include "core/rex_log.h"

namespace refii::settings {

/// Host libraries only. `Owner` is never destroyed: hooks and host threads read it until the
/// process ends.
template <typename Owner>
Owner& Registered() {
  static Owner* const owner = [] {
    auto* created = new Owner();
    if (auto registered = REX_SETTINGS().Register(*created); !registered) {
      REXLOG_ERROR("settings of {} are not registered, {}", created->GetScope(),
                   registered.error().message);
    }
    for (const rex::SettingBase* setting : created->GetOwnedSettings()) {
      std::string old_name = setting->GetName();
      if (const size_t dot = old_name.find('.'); dot != std::string::npos) {
        old_name[dot] = '_';
        REX_SETTINGS().AddAlias(old_name, setting->GetName());
      }
    }
    return created;
  }();
  return *owner;
}

}  // namespace refii::settings
