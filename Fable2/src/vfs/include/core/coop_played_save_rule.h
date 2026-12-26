#pragma once

// Online co-op: the save a joiner was playing is the save their hero is saved into
// (hooks/gui_screen_stub_coop.cpp).
//
// The game saves a joiner's hero, and with it the gold and experience of the visit, into the save named at
// SaveMgr+4, and only the co-op screen's save picker names it (`sub_8243AEF8` → `lhSaveManager_LoadCoopHero`).
// "A hero save is chosen" is that name being non-empty (`sub_8243AE90`), and with none the right page's A opens
// box 39, "you must choose a save game now". A joiner who came from their own game brings the hero they were
// playing without ever opening the picker, so the name stayed empty beside a page that said "Hero ready": the
// box came up, and answering Yes played the visit with no save to write into.
//
// So on an online joiner with no save chosen, the save this machine was playing (SaveMgr+0, the guest's own
// "the save player one plays", `sub_82439630`) is committed as the pick, through the picker's own commit, when
// the joiner's save list holds it. Never in local co-op: there SaveMgr+0 is player one's, which player two's
// hero is never written into. Never over a save already chosen. A played save the list does not hold (a new
// game never saved) is left alone, and the box stands.

#include <cstddef>
#include <cstdint>
#include <string>
#include <string_view>
#include <vector>

namespace refii::coopsave {

/// Save names are content names: compared without case, as the content layer holds them.
constexpr bool SameSave(std::string_view a, std::string_view b) {
  if (a.size() != b.size()) {
    return false;
  }
  for (size_t i = 0; i < a.size(); ++i) {
    const auto lower = [](char c) { return c >= 'A' && c <= 'Z' ? static_cast<char>(c - 'A' + 'a') : c; };
    if (lower(a[i]) != lower(b[i])) {
      return false;
    }
  }
  return true;
}

/// The listed save to commit as the joiner's hero save, or -1 for none: `chosen` the name at SaveMgr+4,
/// `played` the name at SaveMgr+0, `listed` the picker's names in its order (the screen's +404 vector).
inline int32_t PlayedSavePick(bool online_joiner, std::string_view chosen, std::string_view played,
                              const std::vector<std::string>& listed) {
  if (!online_joiner || !chosen.empty() || played.empty()) {
    return -1;
  }
  for (size_t i = 0; i < listed.size(); ++i) {
    if (SameSave(listed[i], played)) {
      return static_cast<int32_t>(i);
    }
  }
  return -1;
}

}  // namespace refii::coopsave
