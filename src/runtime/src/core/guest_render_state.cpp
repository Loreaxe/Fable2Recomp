// refii — the debug channel's switch for the guest's own scene draw, as SHARED STATE.
//
// In librefii_runtime, not the PPC hook set, for the reason target_highlight_state.cpp gives: the
// HOST writes (the debug channel through the host bridge) and the PAYLOAD reads (the DrawScene
// hook in Fable2/src/vfs/src/hooks/boot_lifecycle.cpp). The host may not link the payload, so the switch lives
// here and the payload reaches it through the C entry in core/payload_bridge.h.

#include <atomic>
#include <cstdint>

#include "core/payload_bridge.h"
#include "core/rex_log.h"
#include "core/trial_switches.h"

#if REFII_CLASSIC_GPU
#include <rex/gpu/graphics_system.h>
#endif

namespace {
// -1 follows REFII_GUEST_RENDER, 0 off, 1 on.
std::atomic<int32_t> g_guest_render_override{-1};
// 1 when a driver of the SDK draws the guest's commands in this session, 0 when none does, -1 while the
// boot has not got there.
std::atomic<int32_t> g_guest_gpu{-1};
// 1 when a driver is loaded and cannot use this graphics card. Written before g_guest_gpu.
std::atomic<int32_t> g_guest_gpu_refused{0};
}  // namespace

extern "C" {
int32_t refii_bridge_guest_render_override(void) {
  return g_guest_render_override.load(std::memory_order_relaxed);
}

int32_t refii_bridge_guest_gpu_present(void) {
  return g_guest_gpu.load(std::memory_order_relaxed) > 0 ? 1 : 0;
}

void refii_bridge_guest_cpu_reads_resolve(uint32_t physical_address, uint32_t command_address) {
#if REFII_CLASSIC_GPU
  if (rex::gpu::IGraphicsSystem* graphics = REX_GRAPHICS()) {
    graphics->ExpectResolveRead(physical_address, rex::gpu::ResolveRead::kThisResolve,
                                command_address);
  }
#else
  (void)physical_address;
  (void)command_address;
  REFII_LEFT_OUT("REFII_CLASSIC_GPU", "a resolve the guest's CPU reads");
#endif
}

void refii_bridge_guest_cpu_reads_last_resolve(uint32_t physical_address) {
#if REFII_CLASSIC_GPU
  if (rex::gpu::IGraphicsSystem* graphics = REX_GRAPHICS()) {
    graphics->ExpectResolveRead(physical_address, rex::gpu::ResolveRead::kPreviousResolve);
  }
#else
  (void)physical_address;
  REFII_LEFT_OUT("REFII_CLASSIC_GPU", "a resolve the guest's CPU reads");
#endif
}

/// Stated by the host before the guest's first thread runs, and fixed for the session: 1 or 0, and -1
/// at the start of a boot.
void RefiiVfsSetGuestGpuPresent(int32_t present) {
  g_guest_gpu.store(present < 0 ? -1 : (present != 0 ? 1 : 0), std::memory_order_release);
}

/// Stated just before the 0 above: 1 when the driver is there and cannot use this graphics card.
void RefiiVfsSetGuestGpuRefused(int32_t refused) {
  g_guest_gpu_refused.store(refused != 0 ? 1 : 0, std::memory_order_release);
}

/// What was stated of the graphics card. Read once RefiiVfsGuestGpuState says 0.
int32_t RefiiVfsGuestGpuRefused(void) { return g_guest_gpu_refused.load(std::memory_order_acquire); }

/// What was stated, for the host: 1 the guest draws through a graphics driver, 0 it has none, -1 the
/// boot has not got there yet.
int32_t RefiiVfsGuestGpuState(void) { return g_guest_gpu.load(std::memory_order_acquire); }

/// The debug channel's switch (diagnostic only): 1 on, 0 off, -1 back to the environment's choice.
void RefiiVfsSetGuestRender(int32_t on) {
  g_guest_render_override.store(on < 0 ? -1 : (on != 0 ? 1 : 0), std::memory_order_relaxed);
}
}  // extern "C"
