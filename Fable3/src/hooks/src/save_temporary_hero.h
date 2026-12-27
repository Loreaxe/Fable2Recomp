// refii - the TEMPORARY HERO of a hero-only save, taken out again when the disk refuses the save.
//
// A hero-only package (WriteHeroPackage TU3 sub_822F9608 / disc sub_822F5CA8: the couch partner's, an
// online joiner's own) is not written from the live hero. sub_822FA3C0 / sub_822F6A68 first loads the save
// that is there as a second, whole hero (`li r4,4` + `bl sub_822FC570` 0x822FA470 -> sub_823BF180 ->
// sub_82414AB0 with 4), then opens the file, and sub_823BED18 / sub_8239CAB0 copies the live hero onto
// the second one, writes that, and destroys it. When the open is refused the function answers 0 before
// sub_823BED18, and nothing destroys the second hero: it stays in the entity manager's update list and
// takes part in the same step's update. There its carrying component takes over the items the save names
// (CECCarrying_vf13 0x824013D0), and its physics ran without a character proxy (SIGSEGV reading 0x10 in
// sub_82875C18). The fault is the game's own, with any refused open of herosave.bin.
//
// So the writer's hook asks here what it left. The second hero is the entity the manager takes in while
// its "temporary load" byte is set (+0x139: sub_823BF180 sets it around the load of mode 4 only; the
// other place, sub_823BED18, sets it around the write, when the second hero is known already). It is gone
// once the game's own destroy ran on it. One that is left gets that same destroy: at this point it carries
// nothing yet (its items are made by the copy, CECCarrying_vf15), and the manager's step end deletes it
// (sub_8228B330).

#pragma once

#include <cstdint>

namespace refii::fable3 {

class TemporaryHero {
 public:
  /// EntityManager +0x139, both builds.
  static constexpr uint32_t kLoadingTemporary = 0x139u;

  /// A hero-only writer begins on this thread.
  void Begin() {
    writing_ = true;
    entity_ = 0u;
  }

  /// The manager took `entity` in, its "temporary load" byte being `loading`.
  void Added(uint32_t entity, uint8_t loading) {
    if (writing_ && loading != 0u && entity_ == 0u) {
      entity_ = entity;
    }
  }

  /// The game's destroy ran on `entity`.
  void Destroyed(uint32_t entity) {
    if (entity == entity_) {
      entity_ = 0u;
    }
  }

  /// The writer is done: the temporary hero it left in the world, or 0.
  uint32_t End() {
    const uint32_t left = entity_;
    writing_ = false;
    entity_ = 0u;
    return left;
  }

 private:
  bool writing_ = false;
  uint32_t entity_ = 0u;
};

/// The one of the guest thread that saves.
inline thread_local TemporaryHero t_temporary_hero;

}  // namespace refii::fable3
