// WHAT PLAYER TWO'S "SELECT SAVE" HAS TO OFFER ON THE CO-OP SCREEN, in local co-op. Pure: the caller states
// what the screen's own save listing found (hooks/player_state_hooks.cpp records it at each listing,
// hooks/gui_screen_stub_coop.cpp acts on it); nothing here reads the guest.
//
// THE RULE (the owner's, 26 Dec 2026): player two cannot bring in the hero player one is playing. Local co-op
// is one profile and one save set, so the save player one plays is left out of the list player two picks from
// (hooks/player_state_hooks.cpp, rex_lhGuiCoopScreen_ListPickerSaves). A player with one save (the usual
// case on a fresh install) then has nothing to pick, and player two joins as a henchman.
//
// THE GAME'S OWN TEST COUNTS PLAYER ONE'S SAVE. A couch player two with no profile takes player one's saves
// only when player one has MORE THAN ONE (TU1 `sub_8243A210`: `bl sub_824431E8` 0x8243A2E8, `cmplwi cr6,r3,1`
// 0x8243A2EC, `bgt` 0x8243A2F4; disc `sub_8247B408`, `bl sub_824E68C8` 0x8247B4E0): the one in play and at
// least one other. That count is a content enumeration of its own (`j_XamContentCreateEnumerator`
// 0x824432B0), so it must be made WITH the save in play, or a player with exactly two saves is refused the
// one save they may pick. CountInListing is that count as the listing has to make it.
//
// WHAT Y DOES THEN:
//   kPicker        there is a save to pick: the game's own picker;
//   kNoOtherSave   local co-op, player two is allowed a hero, and there is no saved hero besides the one
//                  player one plays (or there is no save at all): a message box that says so, in our own words
//                  (kNoOtherSaveText), where the game either did nothing (no profile: `sub_8243A3E8` answers
//                  0 and the right page's Y returns) or said only "no saved games" (signed in: box 40);
//   kGameOwn       everything else, as the game has it (an online joiner lists its own saves on its own
//                  machine, a player two that is not allowed a hero has no save source).
//
// A GAME WHOSE OWN PACKAGE IS NOT ON THE DEVICE. A new game is given its package and its name at the New Game
// commit, before the first frame of play (TU1 `sub_82379628` -> `bl sub_82445050` 0x823797FC: `bl
// lhXam_XamContentCreateInternal` 0x82445234, the name `bl lhCharString_Assign` 0x82445358), so a new game not
// yet saved by the player already counts as a save and is the one left out. Only when that package could not be
// made (no device for the user, the save limit, a failed create: `sub_82445050` answers 0 and the commit plays
// on without testing it, 0x82379800) is the game in play on no list. One other save then still fails the
// game's "more than one", and "there is no other saved Hero" would be false: that case is the game's own
// (kGameOwn, nothing offered, as the original). So the box is opened on what the device holds BESIDES the save
// in play (Listing::others), never on the game's count alone.
//
// THE RECORD OF A LISTING LIVES AS LONG AS ONE VISIT OF THE SCREEN (Record). The screen lists at its enter only
// when player two may bring a hero (`!+297 || (+298 && local)`, TU1 0x82435B0C), so a screen entered again with
// player two already in as a henchman lists nothing: what an earlier visit found must be forgotten at the enter
// and at the exit, or its "no other save" would be offered where the game offers nothing, and could reach a
// later online host screen at the same address.

#ifndef REFII_CORE_COOP_PICKER_RULE_H
#define REFII_CORE_COOP_PICKER_RULE_H

#include <cstdint>

namespace refii::cooppicker {

/// What one run of the screen's save listing found (TU1 `sub_8243AD48`, disc `sub_8247C000`).
struct Listing {
  /// Local co-op (`Multiplayer.IsLocalCoopGame`): both players' saves are one save set.
  bool local = false;
  /// The listing asked how many saves player one has (`sub_8243A210` reached its count: player two is allowed
  /// a hero, has no profile, and player one is signed in).
  bool counted = false;
  /// That count as the game was told it, the save player one plays included.
  uint32_t saves = 0u;
  /// The same count with the save player one plays left out: the saves on the device besides it. Equal to
  /// `saves` when the game in play has no package on the device.
  uint32_t others = 0u;
  /// The listing named a user whose saves it lists (`+292 != -1`).
  bool lists_user = false;
  /// The saves on player two's list (`(+408 - +404) / 4`), the save player one plays left out.
  uint32_t listed = 0u;
};

enum class Offer : uint8_t { kGameOwn, kPicker, kNoOtherSave };

/// What player two's Y has to offer after `listing`.
constexpr Offer OfferOf(const Listing& listing) {
  if (listing.lists_user) {
    return listing.listed != 0u ? Offer::kPicker : listing.local ? Offer::kNoOtherSave : Offer::kGameOwn;
  }
  // No user's saves are listed. Ours to explain only when the game's own count turned the list down (one save
  // or none, in local co-op) AND the device holds no save besides the one in play.
  return listing.local && listing.counted && listing.saves <= 1u && listing.others == 0u ? Offer::kNoOtherSave
                                                                                         : Offer::kGameOwn;
}

/// A run of the screen's save listing, for the count the game makes inside it.
struct Run {
  /// The listing is running on this thread.
  bool running = false;
  /// A save is left out of every content listing this thread makes while it runs: the one player one plays.
  bool omits = false;
  /// The game asked its count inside this run; `saves` what it was told, `others` the count without the save
  /// in play (Listing::counted, ::saves, ::others).
  bool counted = false;
  uint32_t saves = 0u;
  uint32_t others = 0u;
};

/// THE GAME'S COUNT OF PLAYER ONE'S SAVES, as it has to be made (TU1 `sub_824431E8`, disc `sub_824E68C8`).
/// `count()` runs the game's own count once and answers it; `leave_out(on)` puts the omission of the save in
/// play in force or lifts it. Inside a listing that leaves a save out the game is told the count WITH that
/// save (its "more than one" means the one in play and another), the count without it is kept for the box,
/// and the omission is back in force afterwards. Outside a listing the count is the game's, made once, and
/// the omission is not touched (the front end's New Game guards).
template <typename LeaveOut, typename Count>
uint32_t CountInListing(Run& run, LeaveOut&& leave_out, Count&& count) {
  if (!run.running) {
    return count();
  }
  uint32_t saves = 0u;
  uint32_t others = 0u;
  if (run.omits) {
    others = count();
    leave_out(false);
    saves = count();
    leave_out(true);
  } else {
    saves = others = count();
  }
  run.counted = true;
  run.saves = saves;
  run.others = others;
  return saves;
}

/// What the last listing of the co-op screen found, kept from the listing to the presses that act on it and
/// no longer than one visit of the screen: Forget at the screen's enter (before the listing it may make) and
/// at its exit.
class Record {
 public:
  constexpr void Forget() {
    screen_ = 0u;
    listing_ = Listing{};
  }
  constexpr void Keep(uint32_t screen, const Listing& listing) {
    screen_ = screen;
    listing_ = listing;
  }
  /// What `screen`'s listing of this visit left player two to pick; the game's own for a screen that has not
  /// listed since it was entered.
  constexpr Offer OfferFor(uint32_t screen) const {
    return screen != 0u && screen == screen_ ? OfferOf(listing_) : Offer::kGameOwn;
  }

 private:
  uint32_t screen_ = 0u;
  Listing listing_;
};

/// Our own text key for the box (Godot/src/Engine/text/Engine_OwnWords.cs states it in every language; the
/// modal's text is resolved there, Engine_UiModalText.Told).
inline constexpr char kNoOtherSaveText[] = "REFII_F2_COOP_NO_OTHER_HERO";

/// The box's id: the game's own "no saved games" box on this screen (kind 2, id 40), whose answer the screen's
/// OnModalAnswer already takes — A closes it and no queued warning follows (`cmpwi cr6,r29,40` 0x8243A8D4).
inline constexpr uint32_t kNoSaveBoxKind = 2u;
inline constexpr uint32_t kNoSaveBoxId = 40u;

}  // namespace refii::cooppicker

#endif  // REFII_CORE_COOP_PICKER_RULE_H
