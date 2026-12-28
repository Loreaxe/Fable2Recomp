// refii - A SAVE THE DISK REFUSED. Neither title has words for it: both writers answer 0 and go on
// without a message, unless the storage device itself is gone (XamContentGetDeviceState 1167: Fable 2 TU1
// sub_82441E88 -> sub_82442090, Fable 3 TU3 sub_822F3798 -> sub_822F39E0, GUI_DEVICE_REMOVED_*). And a
// flush that fails after the writer's last check, or in the close whose result both ignore, is answered
// 1. The runtime puts the last good save back in every case (rexglue shadow content_manager.cpp); the
// hooks on the writers ask it here, answer 0 for a save that is not there, and have the host say it.

#pragma once

#include <cstdint>

#include "core/mod_values.h"

/// 1 when the disk refused a save since this was last asked (content_manager.cpp).
extern "C" int32_t RefiiContentTakeSaveFailure();

namespace refii::saves {

/// The kind a refused save crosses to Godot under, without fields (Engine_SaveRefused): never a bus event.
inline constexpr int32_t kHostSaveRefusedKind = 1008;
/// The same for a new hero's first save: that hero has no save name, so saving again does not help.
inline constexpr int32_t kHostNewHeroRefusedKind = 1009;

/// Before a writer runs: what was refused earlier (a load's open) is not this save's.
inline void ForgetRefusals() { (void)RefiiContentTakeSaveFailure(); }

/// After a writer ran: whether the save is written, `answered` being what the writer thinks. A refused
/// one is told to the player.
inline bool ReallyWritten(bool answered, int32_t kind = kHostSaveRefusedKind) {
  if (RefiiContentTakeSaveFailure() == 0) {
    return answered;
  }
  refii::mods::PostEvent(kind, {});
  return false;
}

}  // namespace refii::saves
