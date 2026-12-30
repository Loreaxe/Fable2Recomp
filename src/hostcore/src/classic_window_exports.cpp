// refii — the classic window: the guest's own finished pictures for the host's window
// (rex/gpu/graphics_system.h, DeliverFrames). Its own unit, apart from what the Modern and Classic Godot
// renderers are fed. Additive and optional exports (the binding tolerates their absence): the ABI number
// is unchanged.

#include <atomic>
#include <cstdint>
#include <cstring>

#include "core/trial_switches.h"
#include "host_abi.h"

#if REFII_CLASSIC_GPU
#include <rex/gpu/graphics_system.h>
#endif

extern "C" int32_t RefiiVfsGuestGpuState(void);
extern "C" int32_t RefiiVfsGuestGpuRefused(void);

namespace {
#if REFII_CLASSIC_GPU
/// The picture taken last, the taking thread's own; its buffer goes back to the driver with the next.
rex::gpu::FrameImage g_picture;
/// Whether the host still has to copy it.
std::atomic<bool> g_waits{false};
#endif
}  // namespace

extern "C" {

/// 1 when this session's guest draws through a graphics driver, 0 when it has none (not asked for, or it
/// found nothing it can use), -1 while the boot has not got there.
REFII_HOST_ABI_EXPORT int32_t RefiiHostGuestGpuState(void) { return RefiiVfsGuestGpuState(); }

/// With a state of 0: 1 when the driver is there and cannot use this graphics card, 0 when there is none.
REFII_HOST_ABI_EXPORT int32_t RefiiHostGuestGpuRefused(void) { return RefiiVfsGuestGpuRefused(); }

/// Starts (1) or stops (0) having the driver deliver its finished pictures. Off at boot.
REFII_HOST_ABI_EXPORT void RefiiHostWantGuestPicture(int32_t wanted) {
#if REFII_CLASSIC_GPU
    if (rex::gpu::IGraphicsSystem* const graphics = REX_GRAPHICS()) {
        graphics->DeliverFrames(wanted != 0);
    }
    if (wanted == 0) {
        g_waits = false;
    }
#else
    (void)wanted;
#endif
}

/// Copies a picture the host has not had yet, R8 G8 B8 X8 with its rows packed, and its size in pixels.
/// Returns its bytes, or 0 when there is none; when that is more than `capacity` nothing is copied and
/// the picture waits for a call with room for it, unless a newer one came. One host thread only.
REFII_HOST_ABI_EXPORT uint32_t RefiiHostTakeGuestPicture(uint8_t* out, uint32_t capacity,
                                                         uint32_t* out_width, uint32_t* out_height) {
#if REFII_CLASSIC_GPU
    if (out_width == nullptr || out_height == nullptr) {
        return 0;
    }
    if (rex::gpu::IGraphicsSystem* const graphics = REX_GRAPHICS();
        graphics != nullptr && graphics->TakeFrame(g_picture)) {
        g_waits = true;
    }
    if (!g_waits) {
        return 0;
    }
    const uint32_t size = static_cast<uint32_t>(g_picture.pixels.size());
    *out_width = g_picture.width;
    *out_height = g_picture.height;
    if (out != nullptr && size <= capacity) {
        std::memcpy(out, g_picture.pixels.data(), size);
        g_waits = false;
    }
    return size;
#else
    (void)out;
    (void)capacity;
    (void)out_width;
    (void)out_height;
    return 0;
#endif
}

/// Frames the guest ended, those of them held back because a pipeline is still being compiled, and
/// pictures that could not be read back. They only count up, and wrap.
REFII_HOST_ABI_EXPORT void RefiiHostGuestPictureCounts(uint32_t* frames, uint32_t* incomplete,
                                                       uint32_t* failed) {
    if (frames == nullptr || incomplete == nullptr || failed == nullptr) {
        return;
    }
    *frames = *incomplete = *failed = 0;
#if REFII_CLASSIC_GPU
    if (const rex::gpu::IGraphicsSystem* const graphics = REX_GRAPHICS()) {
        const rex::gpu::FrameDeliveryCounts counts = graphics->GetFrameDeliveryCounts();
        *frames = static_cast<uint32_t>(counts.frames);
        *incomplete = static_cast<uint32_t>(counts.incomplete);
        *failed = static_cast<uint32_t>(counts.failed);
    }
#endif
}

/// The pipelines of earlier sessions the driver creates in the background at the start of this one, and
/// those of them still to come; both 0 without a driver. While a draw waits for one, no frame ends.
REFII_HOST_ABI_EXPORT void RefiiHostGuestPipelineProgress(uint32_t* stored, uint32_t* pending) {
    if (stored == nullptr || pending == nullptr) {
        return;
    }
    *stored = *pending = 0;
#if REFII_CLASSIC_GPU
    if (const rex::gpu::IGraphicsSystem* const graphics = REX_GRAPHICS()) {
        const rex::gpu::FrameDeliveryCounts counts = graphics->GetFrameDeliveryCounts();
        *stored = counts.stored_pipelines;
        *pending = counts.stored_pipelines_pending;
    }
#endif
}

}  // extern "C"
