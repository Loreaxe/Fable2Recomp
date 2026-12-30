// refii - Fable 3's light map uploads wait for the GPU before their buffer is filled again.
//
// Addresses are the Fable 3 TU3 IDB; the disc's are in the config rows.
//
// The light map cache (dword_835A0950) reads its maps from the bank into one of two buffers
// (cache+0x24 / +0x28, the current one's index at +0x20) and sub_82CFC400 / disc sub_82CC9C18 draws
// them from there into the atlas, then turns to the other buffer. The loader's thread fills that one
// at once, from the frame its last maps were drawn in. The game does not ask whether the GPU has read
// them: its Swap waits for the fence of the swap before (0x82D5A52C) only, so a frame's draws may
// still be outstanding. On the console the disc presumably hid it; from a file on a fast drive
// the next maps stand in the buffer first, and the atlas takes them for the earlier ones: walls
// green or black, another pattern on every load.
//
// Each buffer therefore keeps the fence its draws end with, and is waited for with the game's own
// wait, as sub_82D970D8 does for a buffer of the renderer. Only with a graphics system
// (refii_bridge_guest_gpu_present): without one nothing reads the buffer.

#include <cstdint>
#include <cstring>

#include "core/guest_address.h"
#include "core/payload_bridge.h"
#include "core/rex_ppc.h"
#include "../../vfs/include/fable3_guest_build.h"

REX_EXTERN(__imp__rex_LightMaps_DrawLoaded);
REX_EXTERN(__imp__rex_D3DDevice_BlockOnFence);

namespace {

constexpr uint32_t kGlobalDeviceSlot = 0x82000890u;  // the import VdGlobalDevice: -> the device's pointer
constexpr uint32_t kDeviceFence = 0x2A9Cu;           // the fence the next kick-off writes
constexpr uint32_t kCacheBuffer = 0x20u;             // which of the two buffers is being filled
constexpr uint32_t kWaitReason = 5u;                 // as sub_82D970D8 states it: a resource

// The render thread's alone.
uint32_t g_drawn_by[2] = {0u, 0u};

// The device's variable is the kernel's own physical memory, which the shared helpers leave out.
uint32_t LoadGuestU32(const uint8_t* base, uint32_t address) {
  if (address < 0x10000u) {
    return 0u;
  }
  uint32_t value = 0u;
  std::memcpy(&value, refii::GuestAt(base, address), sizeof(value));
  return __builtin_bswap32(value);
}

uint32_t Device(const uint8_t* base) {
  const uint32_t variable = LoadGuestU32(base, refii::guest::Address(kGlobalDeviceSlot));
  return LoadGuestU32(base, variable);
}

}  // namespace

// void CLightMapCache::DrawLoaded(cache)
REX_EXTERN(rex_LightMaps_DrawLoaded) {
  const uint32_t cache = ctx.r3.u32;
  const uint32_t drawn = LoadGuestU32(base, cache + kCacheBuffer);
  __imp__rex_LightMaps_DrawLoaded(ctx, base);
  if (refii_bridge_guest_gpu_present() == 0) {
    return;
  }

  const uint32_t next = LoadGuestU32(base, cache + kCacheBuffer);
  const uint32_t device = Device(base);
  if (drawn > 1u || next > 1u || drawn == next || device == 0u) {
    return;
  }
  g_drawn_by[drawn] = LoadGuestU32(base, device + kDeviceFence);
  if (g_drawn_by[next] == 0u) {
    return;
  }
  PPCContext wait = ctx;
  wait.r3.u64 = device;
  wait.r4.u64 = g_drawn_by[next];
  wait.r5.u64 = kWaitReason;
  wait.r6.u64 = 0u;
  __imp__rex_D3DDevice_BlockOnFence(wait, base);
  g_drawn_by[next] = 0u;
}
