#include "vfs_hooks_private.h"

#include <cstdint>

#include "core/payload_bridge.h"
#include "hooks/ppc_externs.h"

// A level layer's state, taken at the guest's two workers.
//
//   sub_8231D8F0(world manager r3, layer name hash r4)   activate    (disc sub_823401B0)
//       Puts the hash in the active list (+60, 0x8231D9C0 / disc 0x82340280), spawns the layer's
//       entities when a level is held (+36), and takes the hash out of the deactivated list
//       (+72, `addi r3,r30,72 ; bl` 0x8231DA04 / disc 0x823402C4) on every path.
//   sub_8231DBE0(world manager r3, layer name hash r4)   deactivate  (disc sub_823404A0)
//       Takes the hash out of the active list (0x8231DC88 / disc 0x82340548), puts it in the
//       deactivated list unless it is there (0x8231DD04 / disc 0x823405C4), and, unless the
//       layer's table entry says AlwaysOn, destroys every entity in the world whose layer
//       (+132) is the hash (`bl lhEntity_Destroy` 0x8231DE60 / disc 0x82340720).
//
// One caller each: Lua Layers.ActivateLayer (0x8231D8D4 / disc 0x82340194) and
// Layers.DeactivateLayer (0x8231DBC4 / disc 0x82340484), with the FNV-1 hash of the name.
// So the deactivated list holds the hash when the deactivate worker returns and does not when
// the activate worker returns, and that is stated here at once. The walk's read of the list
// stays: a save load fills both lists without either worker.

REX_EXTERN(rex_lhWorld_ActivateLayer) {
  refii::vfs::EnsureAlternateSignalStack();
  REX_FUNC_PROLOGUE();
  const uint32_t layer_hash = ctx.r4.u32;
  __imp__rex_lhWorld_ActivateLayer(ctx, base);
  refii_bridge_static_world_state_layer(layer_hash, 1);
}

REX_EXTERN(rex_lhWorld_DeactivateLayer) {
  refii::vfs::EnsureAlternateSignalStack();
  REX_FUNC_PROLOGUE();
  const uint32_t layer_hash = ctx.r4.u32;
  __imp__rex_lhWorld_DeactivateLayer(ctx, base);
  refii_bridge_static_world_state_layer(layer_hash, 0);
}
