// refii — unified Modern-mode cloth simulation dispatch suppression.

#include "core/rex_ppc.h"

#include "core/payload_bridge.h"

REX_EXTERN(__imp__rex_lhClothSim_FrameDispatch);

REX_EXTERN(rex_lhClothSim_FrameDispatch) {
  refii_bridge_ensure_alternate_signal_stack();
  // With a graphics system the game draws its own cloth (refii_bridge_guest_gpu_present).
  if (refii_bridge_is_classic_renderer() == 0 && refii_bridge_guest_gpu_present() == 0) {
    ctx.r3.u64 = 0u;
    return;
  }
  __imp__rex_lhClothSim_FrameDispatch(ctx, base);
}
