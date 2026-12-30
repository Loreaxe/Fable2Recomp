// refii — the stack pointer of a function a mid function hook sits in.
//
// Codegen lowers r1 by rex::ppc::kRedZone around every mid function hook call, so that guest code
// the hook calls cannot overwrite what the hooked function keeps below its stack pointer. In the
// hook, ctx.r1 is therefore NOT the hooked function's r1, and nothing warns: a slot read through
// it is the wrong one. A hook that needs the frame takes "ctx" in its register list and asks here.
//
// Only for mid function hooks. A REX_EXTERN / REX_HOOK body is a normal call and its ctx.r1 is
// the caller's own.

#pragma once

#include <cstdint>

#include <rex/ppc/call.h>
#include <rex/ppc/context.h>

namespace refii {

/// The hooked function's own r1. Its stack slot at offset N is HookedFrame(ctx) + N.
inline uint32_t HookedFrame(const PPCContext& ctx) { return ctx.r1.u32 + rex::ppc::kRedZone; }

}  // namespace refii
