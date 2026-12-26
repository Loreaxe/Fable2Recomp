// refii - the pause screen's message box, as the game's own stores to it state it.
//
// The box is no queued box: the screen manager SM (`*(GUI+0x1C)`) holds it in two words, +0x24 (1 idle,
// 2 up) and +0x28 (the screen it shows, 42 `paper.MessageBox`, else 0). The screen input answers it
// while `*(SM+0x28) == 42` (`lwz r11,0x28(r3)` / `cmpwi r11,42` TU3 0x825F942C..0x825F9430, disc
// 0x825CE3A4..0x825CE3A8), the one reader of that value in either build.
//
// EVERY WRITER OF SM+0x28, both builds (each image scanned for a store of 42 to +0x28 of any register,
// for a store of 0 to +0x28 beside a store of 1 to +0x24 of the same register, and the screen
// manager's own functions for any store to +0x28):
//   the build      TU3 sub_825F8F60 / disc sub_825CDEE0: `stw r31(=0),0x28(r29)` 0x825F8F94 / 0x825CDF14,
//                  +0x24 = 1 at 0x825F8F8C / 0x825CDF0C. A new SM has no box.
//   the show       TU3 sub_825F9F38 / disc sub_825CEEB0, only from idle (`cmpwi r11,1` 0x825F9F54 /
//                  0x825CEECC): +0x24 = 2, `stw r10(=42),0x28(r3)` 0x825F9F74 / 0x825CEEEC. Its own
//                  screen set right after is id 0 (`li r4,0` / `bl` 0x825F9F78..0x825F9F88 /
//                  0x825CEEF0..0x825CEF00), which drops nothing.
//   the screen set TU3 sub_825F9618 / disc sub_825CE590 (SM, id, quiet), for every id but 0 and 7
//                  (`cmpwi r28,7` 0x825F9678, `cmpwi r28,0` 0x825F9680 / 0x825CE5F0, 0x825CE5F8):
//                  +0x24 = 1, `stw r10(=0),0x28(r30)` 0x825F96A8 / 0x825CE620.
//   the reset      TU3 sub_825FA150 / disc sub_825CF0C8, always: +0x24 = 1, `stw r10(=0),0x28(r3)`
//                  0x825FA16C / 0x825CF0E4. Its callers: the screen input's two answers through
//                  sub_825FA0C8 / disc sub_825CF040, the input's own tail (0x825F9584 / 0x825CE4FC) and
//                  the box's opener sub_823CDB48 / disc sub_823AB718 for an older one.
// The show, the screen set and the reset are the same code in both builds (equal masked hashes); the
// build differs by one instruction and stores the same two values. The SM's destructor (TU3
// sub_82334A48 / disc sub_8232D740) frees it with the box up or not.
//
// All five are hooked (display_box_hooks.cpp, game_state_hooks.cpp), so the box is tracked here from
// those calls and SM+0x28 is never read.

#pragma once

#include <cstdint>

namespace refii::fable3 {

/// Whether the screen set `SetScreen(SM, id, quiet)` drops the box: every id but 0 and 7.
constexpr bool ScreenSetDropsModal(uint32_t id) { return id != 0u && id != 7u; }

/// The screen manager whose message box is up, by the game's own stores. Not thread safe: its
/// holder locks.
class ModalBox {
 public:
  /// The screen manager the box is up on, 0 for none.
  constexpr uint32_t Manager() const { return manager_; }

  /// What the screen input's `*(SM+0x28) == 42` answers for `manager`.
  constexpr bool UpOn(uint32_t manager) const { return manager != 0u && manager_ == manager; }

  /// The show stored 42 on `manager`. Answers the manager whose box this one replaces, 0 for none.
  constexpr uint32_t Shown(uint32_t manager) {
    const uint32_t before = manager_ == manager ? 0u : manager_;
    manager_ = manager;
    return before;
  }

  /// A store of 0: the reset, the screen set of a dropping id, the build of a new SM, or its
  /// destructor. Answers the manager whose box dropped, 0 when none was up.
  constexpr uint32_t Dropped() {
    const uint32_t before = manager_;
    manager_ = 0u;
    return before;
  }

 private:
  uint32_t manager_ = 0u;
};

}  // namespace refii::fable3
