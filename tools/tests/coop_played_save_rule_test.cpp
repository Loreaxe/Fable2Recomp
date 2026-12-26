// c++ -std=c++20 -Wall -Wextra -Werror -I Fable2/src/vfs/include tools/tests/coop_played_save_rule_test.cpp
#include <cstdio>
#include <cstdlib>
#include <string>
#include <vector>

#include "core/coop_played_save_rule.h"

using namespace refii::coopsave;

#define CHECK(x)                                                   \
  do {                                                             \
    if (!(x)) {                                                    \
      std::fprintf(stderr, "%s:%d: %s\n", __FILE__, __LINE__, #x); \
      std::exit(1);                                                \
    }                                                              \
  } while (0)

int main() {
  static_assert(SameSave("Hero000", "Hero000") && SameSave("Hero000", "HERO000") && !SameSave("Hero000", "Hero001") &&
                !SameSave("Hero00", "Hero000") && SameSave("", ""));

  const std::vector<std::string> listed = {"Hero002", "Hero000", "Hero001"};

  // The report (#203): an online joiner who came from their own game, 'Hero000', and never opened the picker. No
  // save is chosen, so the right page's A would open box 39; the save they were playing is the pick.
  CHECK(PlayedSavePick(true, "", "Hero000", listed) == 1);
  CHECK(PlayedSavePick(true, "", "HERO000", listed) == 1);
  CHECK(PlayedSavePick(true, "", "Hero002", listed) == 0);

  // A save the joiner chose with the picker stands, whichever it is.
  CHECK(PlayedSavePick(true, "Hero001", "Hero000", listed) == -1);
  CHECK(PlayedSavePick(true, "Hero000", "Hero000", listed) == -1);

  // Local co-op and the host: SaveMgr+0 is player one's save, never player two's hero's.
  CHECK(PlayedSavePick(false, "", "Hero000", listed) == -1);

  // A joiner from the title played nothing; a new game never saved is on no list. The box stands for both.
  CHECK(PlayedSavePick(true, "", "", listed) == -1);
  CHECK(PlayedSavePick(true, "", "Hero007", listed) == -1);
  CHECK(PlayedSavePick(true, "", "Hero000", {}) == -1);
  CHECK(PlayedSavePick(true, "", "Hero00", listed) == -1);

  std::puts("coop_played_save_rule_test: ok");
  return 0;
}
