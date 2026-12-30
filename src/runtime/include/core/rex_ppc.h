// The guest side of ReXGlue for hand-written code: PPCContext, the hook macros, the function
// mappings and the prologue the generated code uses. ReXGlue 0.10 had this as <rex/ppc.h>.
#pragma once

// First, so the payload's log macros win over the ones the hook header brings in.
#include "core/rex_log.h"

#include <rex/ppc/context.h>
#include <rex/ppc/hook.h>
#include <rex/ppc/recompiled_code.h>

// The generated code's precompiled header defines this for the generated code only. Same text as
// the SDK's resources/templates/codegen/pch_h.inja: guest memory starts on a 32 byte boundary.
#ifndef REX_FUNC_PROLOGUE
#define REX_FUNC_PROLOGUE() __builtin_assume((reinterpret_cast<size_t>(base) & 0x1F) == 0)
#endif
