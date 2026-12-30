// Fable 3: a level load dropped while its "engine_data" is still loading ends that load too. What
// goes wrong without it, and the addresses of both builds, are in core/engine_data_load.h.
//
// Both hooks run on the 3D Engine thread: the drop out of the render command stream, the step right
// after it in the same frame.

#include <chrono>
#include <cstdint>
#include <cstdlib>

#include "core/engine_data_load.h"
#include "core/rex_log.h"
#include "core/rex_ppc.h"
#include "../../vfs/include/fable3_guest_build.h"
#include "mod_seam.h"

REX_EXTERN(__imp__rex_lhEngineData_StepLoad);
REX_EXTERN(__imp__rex_lhEngineData_AdvanceLoad);
REX_EXTERN(__imp__rex_lhEngineData_DropAll);

namespace {

namespace load = refii::engine_data;
using refii::fable3::seam::CallSlot;
using refii::fable3::seam::Frame;
using refii::fable3::seam::LoadU32;
using refii::fable3::seam::StoreU32;

constexpr uint32_t kLoadStep = 0x83597344u;
constexpr uint32_t kLoadStream = 0x835A0958u;
constexpr uint32_t kReleaseSlot = 2u;  // vtable +8, what the game calls on the stream itself

int64_t NowMs() {
  return std::chrono::duration_cast<std::chrono::milliseconds>(
             std::chrono::steady_clock::now().time_since_epoch())
      .count();
}

}  // namespace

/// (loader): waits for the graphics card, frees every atlas page, sets the loader back to its start.
REX_EXTERN(rex_lhEngineData_DropAll) {
  const uint32_t loader_step = LoadU32(base, ctx.r3.u32 + 4u);
  __imp__rex_lhEngineData_DropAll(ctx, base);

  const uint32_t step = LoadU32(base, refii::guest::Address(kLoadStep));
  if (!load::DropEndsLoad(loader_step, load::kFable3LoaderWaits, step)) {
    return;
  }
  // The game clears its stream pointer only inline, within the parse: no function of its own does it.
  const uint32_t stream_at = refii::guest::Address(kLoadStream);
  const uint32_t stream = LoadU32(base, stream_at);
  PPCContext work = Frame(ctx);
  if (load::HoldsStream(step) && stream != 0u) {
    StoreU32(base, stream_at, 0u);
    CallSlot(work, base, stream, kReleaseSlot);
  }
  // The game's own StepLoad, not the hook below, whose hold could keep the last step.
  load::End(step, [&] { __imp__rex_lhEngineData_AdvanceLoad(work, base); },
            [&] { __imp__rex_lhEngineData_StepLoad(work, base); });
  REXLOG_INFO("Refii engine_data: its level load was dropped at step {}; the load ends with it", step);
}

/// Returns 0 while the load runs. Hooked only for the test's hold.
REX_EXTERN(rex_lhEngineData_StepLoad) {
  static load::Hold hold = load::Hold::FromText(std::getenv("REFII_HOLD_ENGINE_DATA"));
  if (hold.Set() && hold.Keeps(LoadU32(base, refii::guest::Address(kLoadStep)), NowMs())) {
    ctx.r3.u64 = 0u;
    return;
  }
  __imp__rex_lhEngineData_StepLoad(ctx, base);
}
