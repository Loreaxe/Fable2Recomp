#include <cstdint>
#include <cstring>

#include "core/rex_ppc.h"

#include "core/guest_build.h"
#include "core/guest_memory.h"
#include "core/light_switch_scope.h"
#include "core/payload_bridge.h"

REX_EXTERN(__imp__rex_CECGraphicAppearanceLight_SetAsActive);
REX_EXTERN(__imp__rex_CECGraphicAppearanceLight_MarkDirty);
REX_EXTERN(__imp__rex_CECGraphicAppearanceLight_SendActivePacket);
REX_EXTERN(__imp__rex_CECGraphicAppearanceLight_ApplyDefinition);
REX_EXTERN(__imp__rex_CECGraphicAppearanceLight_Serialize);
REX_EXTERN(__imp__rex_Weather_AddSnowPush);

namespace {

using refii::guestmem::LoadGuestF32;
using refii::guestmem::LoadGuestF64;
using refii::guestmem::LoadGuestU32;
using refii::guestmem::LoadGuestU8;
using refii::guestmem::PlausibleGuest;

constexpr uint32_t kLightEntityOffset = 4u;
constexpr uint32_t kEntityRecordHashOffset = 0x1Cu;
constexpr uint32_t kLightBlueOffset = 16u;
constexpr uint32_t kLightGreenOffset = 17u;
constexpr uint32_t kLightRedOffset = 18u;
constexpr uint32_t kLightRangeOffset = 24u;
constexpr uint32_t kLightActiveOffset = 136u;

constexpr uint32_t kWeatherPushSlotsOffset = 80u;
constexpr uint32_t kWeatherPushInvDistOffset = 336u;
constexpr uint32_t kWeatherClockTu1 = 0x83496E18u;

void EmitF2LightState(const uint8_t* base, uint32_t light, bool include_color_and_radius) {
  const uint32_t entity = LoadGuestU32(base, light + kLightEntityOffset);
  if (!PlausibleGuest(entity)) {
    return;
  }
  const uint32_t record_hash = LoadGuestU32(base, entity + kEntityRecordHashOffset);
  if (record_hash == 0u) {
    return;
  }

  RefiiLightStateChangeEvent ev{};
  ev.record_hash = record_hash;
  ev.entity_addr = entity;
  ev.active = LoadGuestU8(base, light + kLightActiveOffset) != 0u ? 1u : 0u;
  if (include_color_and_radius) {
    constexpr float kInv255 = 1.0f / 255.0f;
    ev.flags = static_cast<uint8_t>(REFII_LIGHT_EVENT_HAS_COLOR | REFII_LIGHT_EVENT_HAS_RADIUS);
    ev.b = static_cast<float>(LoadGuestU8(base, light + kLightBlueOffset)) * kInv255;
    ev.g = static_cast<float>(LoadGuestU8(base, light + kLightGreenOffset)) * kInv255;
    ev.r = static_cast<float>(LoadGuestU8(base, light + kLightRedOffset)) * kInv255;
    ev.radius = LoadGuestF32(base, light + kLightRangeOffset);
  }
  refii_bridge_lighting_push_light_state(&ev);
}

// Slot 8 `sub_825C0CC0(light r3, definition r4)` (disc `sub_8255DD40`) stores the definition's
// InitialActive straight into +136 (`stb r3,136(r28)` 0x825C1344 / disc 0x8255E3C4), and slot 9
// `sub_825C14B8(light r3, archive r4, r5)` (disc `sub_8255E538`) reads or writes +136 and +137
// through the archive (`addi r5,r31,136` 0x825C18C4 / disc 0x8255E944) with no setter. Each is
// stated only when it left Active other than it found it, so a level's worth of lights taking
// their definitions does not fill the ring with what the level data already says.
void EmitIfActiveChanged(const uint8_t* base, uint32_t light, bool valid, uint8_t before) {
  if (valid && refii_bridge_is_classic_renderer() == 0 &&
      (LoadGuestU8(base, light + kLightActiveOffset) != 0u) != (before != 0u)) {
    EmitF2LightState(base, light, false);
  }
}

}  // namespace

REX_EXTERN(rex_CECGraphicAppearanceLight_SetAsActive) {
  refii_bridge_ensure_alternate_signal_stack();
  const uint32_t light = ctx.r3.u32;
  {
    // The packet function it calls is hooked too; this call's one statement is the one below.
    const refii::lighting::LightSwitchScope in_switch;
    __imp__rex_CECGraphicAppearanceLight_SetAsActive(ctx, base);
  }
  if (refii_bridge_is_classic_renderer() == 0 && base != nullptr && PlausibleGuest(light)) {
    EmitF2LightState(base, light, false);
  }
}

REX_EXTERN(rex_CECGraphicAppearanceLight_MarkDirty) {
  refii_bridge_ensure_alternate_signal_stack();
  const uint32_t light = ctx.r3.u32;
  __imp__rex_CECGraphicAppearanceLight_MarkDirty(ctx, base);
  if (refii_bridge_is_classic_renderer() == 0 && base != nullptr && PlausibleGuest(light)) {
    EmitF2LightState(base, light, true);
  }
}

// `sub_825C1DC0(CECGraphicAppearanceLight* r3)` (disc `sub_8255EF98`) sends the light's Active to
// a co-op partner; the game calls it at every change of Active (+136): on (0x825C1BF0 / disc
// 0x8255EDC8) and off without a fade (0x825C1C2C / 0x8255EE04) in Light.SetAsActive, and the end
// of a fade out in the per-tick update, slot 14 (`stb r11,136(r31) ; stb r11,137(r31) ; bl`
// 0x825C19F8..0x825C1A00 / disc 0x8255EBD0..0x8255EBD8), which no other hooked call follows: a
// light that faded out was left on. Its fourth caller (0x8233A3A4 / disc 0x8231CD7C) restates a
// light to a partner, which says nothing new here. Inside Light.SetAsActive the switch's own hook
// states the light when it returns, so this one keeps quiet there: one change, one event
// (core/light_switch_scope.h).
REX_EXTERN(rex_CECGraphicAppearanceLight_SendActivePacket) {
  refii_bridge_ensure_alternate_signal_stack();
  const uint32_t light = ctx.r3.u32;
  __imp__rex_CECGraphicAppearanceLight_SendActivePacket(ctx, base);
  if (refii::lighting::PacketStatesLight() && refii_bridge_is_classic_renderer() == 0 && base != nullptr &&
      PlausibleGuest(light)) {
    EmitF2LightState(base, light, false);
  }
}

REX_EXTERN(rex_CECGraphicAppearanceLight_ApplyDefinition) {
  refii_bridge_ensure_alternate_signal_stack();
  const uint32_t light = ctx.r3.u32;
  const bool valid = base != nullptr && PlausibleGuest(light);
  const uint8_t before = valid ? LoadGuestU8(base, light + kLightActiveOffset) : 0u;
  __imp__rex_CECGraphicAppearanceLight_ApplyDefinition(ctx, base);
  EmitIfActiveChanged(base, light, valid, before);
}

REX_EXTERN(rex_CECGraphicAppearanceLight_Serialize) {
  refii_bridge_ensure_alternate_signal_stack();
  const uint32_t light = ctx.r3.u32;
  const bool valid = base != nullptr && PlausibleGuest(light);
  const uint8_t before = valid ? LoadGuestU8(base, light + kLightActiveOffset) : 0u;
  __imp__rex_CECGraphicAppearanceLight_Serialize(ctx, base);
  EmitIfActiveChanged(base, light, valid, before);
}

REX_EXTERN(rex_Weather_AddSnowPush) {
  refii_bridge_ensure_alternate_signal_stack();
  const uint32_t weather = ctx.r3.u32;
  __imp__rex_Weather_AddSnowPush(ctx, base);
  if (refii_bridge_is_classic_renderer() == 0 && base != nullptr && PlausibleGuest(weather)) {
    RefiiSnowPushEvent ev{};
    ev.clock_seconds =
        static_cast<float>(LoadGuestF64(base, refii::guest::Address(kWeatherClockTu1)));
    for (uint32_t i = 0u; i < 64u; ++i) {
      ev.slots[i] = LoadGuestF32(base, weather + kWeatherPushSlotsOffset + i * 4u);
    }
    for (uint32_t i = 0u; i < 8u; ++i) {
      ev.slots[64u + i] = LoadGuestF32(base, weather + kWeatherPushInvDistOffset + i * 4u);
    }
    refii_bridge_lighting_push_snow_pushes(&ev);
  }
}
