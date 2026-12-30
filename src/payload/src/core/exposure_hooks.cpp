// refii — the picture's brightness, measured by the game's CPU in both titles.

#include <cstdint>

#include "core/guest_memory.h"
#include "core/payload_bridge.h"
#include "core/rex_ppc.h"

REX_EXTERN(__imp__rex_lhPostFx_LuminanceHistogram);

// The game draws the last frame's brightness into a small float surface, resolves it and sorts its
// texels into a histogram here, on the CPU; the exposure and the tone curve follow from that. Without
// the resolve in guest memory it counts zeroes and the exposure stands at its upper limit. r4 is the
// surface; its texture (+4) names the base in the fetch constant's second word (+32, bits 12-31).
// That base is the CPU's address: from 0xE0000000 up, the physical one is a page further.
//
// The address is stated for the resolve that comes next. The exposure moves by a twentieth a frame, so
// a picture one frame older serves as well, and the GPU is not waited for.
REX_EXTERN(rex_lhPostFx_LuminanceHistogram) {
  refii_bridge_ensure_alternate_signal_stack();
  if (refii_bridge_guest_gpu_present() != 0 && refii::guestmem::PlausibleGuest(ctx.r4.u32)) {
    const uint32_t texture = refii::guestmem::LoadGuestU32(base, ctx.r4.u32 + 4u);
    if (refii::guestmem::PlausibleGuest(texture)) {
      const uint32_t address = refii::guestmem::LoadGuestU32(base, texture + 32u) & 0xFFFFF000u;
      refii_bridge_guest_cpu_reads_last_resolve(
          (address + (address >= 0xE0000000u ? 0x1000u : 0u)) & 0x1FFFFFFFu);
    }
  }
  __imp__rex_lhPostFx_LuminanceHistogram(ctx, base);
}
