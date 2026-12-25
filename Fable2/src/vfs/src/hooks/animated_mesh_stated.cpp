#include "vfs_hooks_private.h"

#include <cstdint>

#include "core/fable2_entity_walk.h"
#include "hooks/ppc_externs.h"

// An animated mesh's model, taken at the guest's setter.
//
//   sub_8257E828(CECGraphicAppearanceAnimatedMesh* r3, const uint32_t* r4)   (disc sub_82550450)
//       Component 6. Stores the model `lwz r11,0(r4) ; stw r11,0x20(r3)` (0x8257E83C / 0x8257E844;
//       disc 0x82550464 / 0x8255046C), the field the definition apply (slot 8) filled; r3+4 is the
//       owning entity (`lwz r11,4(r3)` 0x8257E848 / 0x82550470). It then raises the appearance's
//       changed notice unless one is pending. Seven callers in each build: the upgradeable
//       furniture's level apply (TU1 0x825CB47C in sub_825CB190, disc 0x8256109C in sub_82560DB0),
//       Decapitatable.Decapitate, the hollow man's crumble and return underground, CECElectrified
//       (two sites) and GraphicAppearance.DebugSkeletonise.
//
// The entity keeps its address and the walk holds the model it sampled, so a model unlike the one
// held has the walk sample the entity now. An animated mesh is never drawn by the static world,
// so there is no record to release as the static mesh's setter does.

REX_EXTERN(rex_CECGraphicAppearanceAnimatedMesh_SetMesh) {
  refii::vfs::EnsureAlternateSignalStack();
  REX_FUNC_PROLOGUE();
  const uint32_t component = ctx.r3.u32;
  const uint32_t model_at = ctx.r4.u32;
  const bool valid = base != nullptr && component >= 0x10000u && component < 0xC0000000u &&
                     model_at >= 0x10000u && model_at < 0xC0000000u;
  const uint32_t held = valid ? refii::vfs::LoadGuestU32(base, component + 0x20u) : 0u;
  const uint32_t stated = valid ? refii::vfs::LoadGuestU32(base, model_at) : 0u;
  __imp__rex_CECGraphicAppearanceAnimatedMesh_SetMesh(ctx, base);
  if (!valid || stated == held) {
    return;
  }
  refii::fable2::walk::MarkPartitionEntityDirty(refii::vfs::LoadGuestU32(base, component + 4u));
}
