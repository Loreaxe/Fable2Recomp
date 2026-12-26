// refii - the pause screen's message box tracked from the game's own stores
// (Fable3/src/hooks/src/modal_box_rule.h), run through the orders the game makes those stores in.
// Header-only, no guest. Exits non-zero on the first difference.

#include <cstdint>
#include <cstdio>
#include <initializer_list>

#include "modal_box_rule.h"

using refii::fable3::ModalBox;
using refii::fable3::ScreenSetDropsModal;

namespace {

constexpr uint32_t kSm = 0x40001000u;
constexpr uint32_t kNewSm = 0x40002000u;

// The screen set keeps the box for ids 0 and 7 alone (`cmpwi r28,7` / `cmpwi r28,0` TU3 0x825F9678 /
// 0x825F9680): the show's own set is id 0, and every screen the pause menu goes to drops it.
static_assert(!ScreenSetDropsModal(0u) && !ScreenSetDropsModal(7u));
static_assert(ScreenSetDropsModal(1u) && ScreenSetDropsModal(6u) && ScreenSetDropsModal(8u) && ScreenSetDropsModal(42u));

/// What the hooks do at the screen set (game_state_hooks.cpp).
uint32_t ScreenSet(ModalBox& box, uint32_t id) { return ScreenSetDropsModal(id) ? box.Dropped() : 0u; }

int g_failed = 0;

void Check(bool ok, const char* what) {
  if (!ok) {
    std::printf("modal_box_rule: FAILED %s\n", what);
    ++g_failed;
  }
}

}  // namespace

int main() {
  {
    // A screen manager as its build leaves it: no box, and nothing to drop.
    ModalBox box;
    Check(box.Manager() == 0u && !box.UpOn(kSm) && !box.UpOn(0u), "a new screen manager has no box");
    Check(box.Dropped() == 0u, "a drop with no box up states none");
    Check(ScreenSet(box, 5u) == 0u, "a screen set with no box up states none");
  }
  {
    // The show, then its own screen set (id 0) on its way out: the box stays up for the input.
    ModalBox box;
    Check(box.Shown(kSm) == 0u, "the first show replaces nothing");
    Check(ScreenSet(box, 0u) == 0u && box.UpOn(kSm), "the show's own screen set (id 0) keeps the box");
    Check(ScreenSet(box, 7u) == 0u && box.UpOn(kSm), "screen 7 keeps the box");
    Check(!box.UpOn(kNewSm), "the box is up on its own screen manager only");
    // The input's answer runs the reset: the box drops once, and a second reset states nothing.
    Check(box.Dropped() == kSm && box.Manager() == 0u && !box.UpOn(kSm), "the reset drops the box");
    Check(box.Dropped() == 0u, "a second reset states no second close");
  }
  {
    // A screen set of any other id drops it, as the reset does.
    for (const uint32_t id : {1u, 2u, 3u, 4u, 5u, 6u, 8u, 9u, 42u}) {
      ModalBox box;
      box.Shown(kSm);
      Check(ScreenSet(box, id) == kSm && !box.UpOn(kSm), "a screen set of a dropping id drops the box");
    }
  }
  {
    // The opener resets an older box first, then shows: one close, one show, the box up again.
    ModalBox box;
    box.Shown(kSm);
    Check(box.Dropped() == kSm, "the opener's reset of the older box");
    Check(box.Shown(kSm) == 0u && box.UpOn(kSm), "the show after the opener's reset");
    // A show stated twice on one screen manager replaces nothing.
    Check(box.Shown(kSm) == 0u && box.UpOn(kSm), "a second show on the same screen manager");
  }
  {
    // The GUI's rebuild builds the new screen manager before it destroys the old one: the build's
    // store of 0 drops what was tracked, and the old one's destructor finds nothing left.
    ModalBox box;
    box.Shown(kSm);
    Check(box.Dropped() == kSm && !box.UpOn(kSm) && !box.UpOn(kNewSm), "the build of a new screen manager");
    Check(box.Dropped() == 0u, "the old screen manager's destructor after the build");
    // A box shown on a screen manager while another's is still tracked names the one it replaces.
    box.Shown(kSm);
    Check(box.Shown(kNewSm) == kSm && box.UpOn(kNewSm) && !box.UpOn(kSm), "a show on another screen manager");
  }
  if (g_failed != 0) {
    return 1;
  }
  std::puts("modal_box_rule: ok");
  return 0;
}
