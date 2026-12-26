// What player two's "Select Save" has to offer on the co-op screen
// (Fable2/src/vfs/include/core/coop_picker_rule.h):
// player two cannot bring in the hero player one is playing, and is told so when that leaves nothing to pick.
// Build: c++ -std=c++20 -Wall -Wextra -Werror -I Fable2/src/vfs/include tools/tests/coop_picker_rule_test.cpp && ./a.out
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

#include "core/coop_picker_rule.h"

using namespace refii::cooppicker;

#define CHECK(x)                                                   \
  do {                                                             \
    if (!(x)) {                                                    \
      std::fprintf(stderr, "%s:%d: %s\n", __FILE__, __LINE__, #x); \
      std::exit(1);                                                \
    }                                                              \
  } while (0)

namespace {

/// A couch player two with no profile: the listing counts player one's saves, the one in play included, and
/// lists them only when there is more than one (the game's own test); the list leaves the one in play out.
constexpr Listing NoProfile(uint32_t saves) {
  Listing listing;
  listing.local = true;
  listing.counted = true;
  listing.saves = saves;
  listing.others = saves > 0u ? saves - 1u : 0u;
  listing.lists_user = saves > 1u;
  listing.listed = saves > 1u ? saves - 1u : 0u;
  return listing;
}

/// The same player two in a game that has no package of its own on the device (a new game whose package could
/// not be made): nothing is left out, so every save counted is another hero's.
constexpr Listing NoProfileNoPackage(uint32_t saves) {
  Listing listing;
  listing.local = true;
  listing.counted = true;
  listing.saves = saves;
  listing.others = saves;
  listing.lists_user = saves > 1u;
  listing.listed = saves > 1u ? saves : 0u;
  return listing;
}

/// A stand-in for the device and the game around the count: the saves on it, the one the content layer leaves
/// out while the omission is in force, and the game's own test and listing (`sub_8243A210`: more than one
/// save; the list is an enumeration of its own, made with the omission in force).
struct Device {
  std::vector<std::string> saves;
  std::string in_play;
  bool omission = false;
  int counts = 0;
  int switches = 0;

  uint32_t Enumerate() const {
    uint32_t found = 0u;
    for (const std::string& save : saves) {
      found += omission && save == in_play ? 0u : 1u;
    }
    return found;
  }

  /// The count's hook as hooks/player_state_hooks.cpp makes it.
  uint32_t HookedCount(Run& run) {
    return CountInListing(
        run,
        [&](bool on) {
          omission = on;
          ++switches;
        },
        [&]() {
          ++counts;
          return Enumerate();
        });
  }

  /// One run of the screen's listing for a couch player two with no profile, as the listing's hook frames it.
  Listing List() {
    Run run;
    run.running = true;
    run.omits = !in_play.empty();
    omission = run.omits;
    const bool lists = HookedCount(run) > 1u;
    Listing found;
    found.local = true;
    found.counted = run.counted;
    found.saves = run.saves;
    found.others = run.others;
    found.lists_user = lists;
    found.listed = lists ? Enumerate() : 0u;
    omission = false;
    return found;
  }
};

/// A couch player two signed in to the shared profile: no count, the list is the saves less the one in play.
constexpr Listing SignedIn(uint32_t saves) {
  Listing listing;
  listing.local = true;
  listing.lists_user = true;
  listing.listed = saves > 0u ? saves - 1u : 0u;
  return listing;
}

}  // namespace

// One save, the one player one plays: nothing to pick, and the box says why.
static_assert(OfferOf(NoProfile(1u)) == Offer::kNoOtherSave);
static_assert(OfferOf(SignedIn(1u)) == Offer::kNoOtherSave);
// No save at all: the same answer, there is no other saved hero.
static_assert(OfferOf(NoProfile(0u)) == Offer::kNoOtherSave);
static_assert(OfferOf(NoProfileNoPackage(0u)) == Offer::kNoOtherSave);
// Two saves: the other one is player two's to pick. This is the case the count must take the save in play for.
static_assert(OfferOf(NoProfile(2u)) == Offer::kPicker);
// The game in play has no package and the device holds ONE save, another hero's: the game's "more than one"
// turns the list down, and "there is no other saved Hero" would be false. The game's own, no box of ours.
static_assert(OfferOf(NoProfileNoPackage(1u)) == Offer::kGameOwn);
static_assert(OfferOf(NoProfileNoPackage(2u)) == Offer::kPicker);
static_assert(OfferOf(SignedIn(2u)) == Offer::kPicker);
static_assert(OfferOf(NoProfile(10u)) == Offer::kPicker);

int main() {
  // THE COUNT, RUN. Two saves, player one plays "Hero000": the game is told 2 (the one in play and another), so
  // its "more than one" passes and the list holds the one save player two may pick. The omission is back in
  // force after the count, so the list itself still leaves the save in play out.
  {
    Device device{{"Hero000", "Hero001"}, "Hero000"};
    Run run;
    run.running = true;
    run.omits = true;
    device.omission = true;
    CHECK(device.HookedCount(run) == 2u);
    CHECK(run.counted && run.saves == 2u && run.others == 1u);
    CHECK(device.omission);
    CHECK(device.Enumerate() == 1u);

    const Listing found = device.List();
    CHECK(found.lists_user && found.listed == 1u);
    CHECK(OfferOf(found) == Offer::kPicker);
    CHECK(!device.omission);
  }

  // The count made WITHOUT the save in play (the fault this rule names) would tell the game 1: two saves read
  // as one and the player is refused the one save they may pick. That is the device's plain enumeration under
  // the omission, which the hooked count must not answer.
  {
    Device device{{"Hero000", "Hero001"}, "Hero000"};
    device.omission = true;
    const uint32_t short_count = device.Enumerate();
    CHECK(short_count == 1u);
    Run run;
    run.running = true;
    run.omits = true;
    CHECK(device.HookedCount(run) != short_count);
  }

  // One save, the one in play: the game is told 1 and lists nothing; nothing else is on the device: the box.
  {
    Device device{{"Hero000"}, "Hero000"};
    const Listing found = device.List();
    CHECK(found.counted && found.saves == 1u && found.others == 0u && !found.lists_user);
    CHECK(OfferOf(found) == Offer::kNoOtherSave);
  }

  // Ten saves: nine to pick.
  {
    Device device{{"Hero000", "Hero001", "Hero002", "Hero003", "Hero004", "Hero005", "Hero006", "Hero007", "Hero008",
                   "Hero009"},
                  "Hero005"};
    const Listing found = device.List();
    CHECK(found.saves == 10u && found.others == 9u && found.listed == 9u);
    CHECK(OfferOf(found) == Offer::kPicker);
  }

  // A game with no package of its own (nothing is named, nothing left out), one other save on the device: the
  // count is made once, the omission is never switched, the game refuses, and the box is NOT ours to open.
  {
    Device device{{"Hero001"}, ""};
    const Listing found = device.List();
    CHECK(device.counts == 1 && device.switches == 0);
    CHECK(found.counted && found.saves == 1u && found.others == 1u && !found.lists_user);
    CHECK(OfferOf(found) == Offer::kGameOwn);
  }

  // A stale name: the save manager names a save that is not on the device (the package was not made and an
  // earlier name stayed). Nothing is in fact left out, so the one save there is another hero's: not our box.
  {
    Device device{{"Hero001"}, "Hero000"};
    const Listing found = device.List();
    CHECK(found.saves == 1u && found.others == 1u);
    CHECK(OfferOf(found) == Offer::kGameOwn);
  }

  // Outside a listing (the front end's New Game guards) the count is the game's: made once, the omission not
  // touched, nothing recorded.
  {
    Device device{{"Hero000", "Hero001", "Hero002"}, "Hero000"};
    Run run;
    CHECK(device.HookedCount(run) == 3u);
    CHECK(device.counts == 1 && device.switches == 0);
    CHECK(!run.counted && run.saves == 0u && run.others == 0u);
  }

  // THE RECORD LASTS ONE VISIT OF THE SCREEN. One save; the screen opens and lists: "no other save". Player two
  // joins as a henchman and the screen is left. Opened again, at the same address, it does not list (player two
  // is present and not a hero): nothing may be left of the first visit, so no prompt and no box.
  {
    constexpr uint32_t kScreen = 0x40003000u;
    Record record;
    CHECK(record.OfferFor(kScreen) == Offer::kGameOwn);

    record.Forget();                        // the first visit's enter
    record.Keep(kScreen, NoProfile(1u));    // its listing
    CHECK(record.OfferFor(kScreen) == Offer::kNoOtherSave);
    CHECK(record.OfferFor(kScreen + 0x100u) == Offer::kGameOwn);
    CHECK(record.OfferFor(0u) == Offer::kGameOwn);
    record.Forget();                        // its exit

    record.Forget();                        // the second visit's enter; no listing follows
    CHECK(record.OfferFor(kScreen) == Offer::kGameOwn);

    // The exit alone is enough (a later online host screen at the same address), and so is the enter alone.
    record.Keep(kScreen, NoProfile(1u));
    record.Forget();
    CHECK(record.OfferFor(kScreen) == Offer::kGameOwn);

    // A visit that does list is answered by its own listing, never by an older one.
    record.Keep(kScreen, NoProfile(1u));
    record.Forget();
    record.Keep(kScreen, NoProfile(3u));
    CHECK(record.OfferFor(kScreen) == Offer::kPicker);
    static_assert(Record{}.OfferFor(0x40003000u) == Offer::kGameOwn);
  }

  // The game's own, untouched: an online joiner lists its own saves on its own machine (an empty list there is
  // the game's "no saved games"), and a listing that named no user without asking the count (player two not
  // allowed a hero, player one signed out, no device) has no save source.
  {
    Listing joiner;
    joiner.lists_user = true;
    CHECK(OfferOf(joiner) == Offer::kGameOwn);
    joiner.listed = 3u;
    CHECK(OfferOf(joiner) == Offer::kPicker);

    Listing barred;
    barred.local = true;
    CHECK(OfferOf(barred) == Offer::kGameOwn);
    Listing online_none;
    online_none.counted = true;
    online_none.saves = 1u;
    CHECK(OfferOf(online_none) == Offer::kGameOwn);
    CHECK(OfferOf(Listing{}) == Offer::kGameOwn);
  }

  // A count above one that still named no user is a device refusal (`sub_82441DE0`), not ours to explain.
  {
    Listing device = NoProfile(4u);
    device.lists_user = false;
    device.listed = 0u;
    CHECK(OfferOf(device) == Offer::kGameOwn);
  }

  // The box: our own key (never one of the game's), on the game's "no saved games" box of this screen.
  CHECK(std::strncmp(kNoOtherSaveText, "REFII_", 6) == 0);
  CHECK(std::strcmp(kNoOtherSaveText, "REFII_F2_COOP_NO_OTHER_HERO") == 0);
  CHECK(kNoSaveBoxKind == 2u && kNoSaveBoxId == 40u);

  std::puts("coop_picker_rule: ok");
  return 0;
}
