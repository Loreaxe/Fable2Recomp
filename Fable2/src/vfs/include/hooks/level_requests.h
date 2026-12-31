// A level change asked for while another one runs (hooks/level_requests.cpp, core/level_requests.h).
#pragma once

#include <cstdint>

#include "core/rex_ppc.h"

namespace refii::vfs {

/// Lets the kept level requests go on once no level change runs. Every guest tick, before the posted
/// actions and the mods' ticks, which may ask for more.
void PumpLevelRequests(PPCContext& ctx, uint8_t* base);

}  // namespace refii::vfs
