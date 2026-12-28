// The save create a new hero still owes after a refusal (src/runtime/include/core/save_owed_create.h).
// Build: c++ -std=c++20 -I src/runtime/include tools/tests/save_owed_create_test.cpp && ./a.out

#include <cstdio>

#include "core/save_owed_create.h"

int main() {
  int failed = 0;
  const auto check = [&failed](bool ok, const char* what) {
    if (!ok) {
      std::printf("save_owed_create: FAILED %s\n", what);
      ++failed;
    }
  };

  refii::saves::OwedCreate owed;
  check(!owed.Owes(0, ""), "nothing is owed before a create was refused");

  owed.Created(0, false, "");
  check(owed.Owes(0, ""), "a refused create is owed at the next save");
  check(!owed.Owes(1, ""), "it is that user's alone");
  owed.Created(0, false, "");
  check(owed.Owes(0, ""), "refused again, it is still owed");
  owed.Created(0, true, "Hero000");
  check(!owed.Owes(0, "Hero000"), "made, it is owed no longer");

  owed.Created(0, false, "");
  check(!owed.Owes(0, "Hero003"), "a save that was loaded since has its ID");
  check(!owed.Owes(0, ""), "and the old debt is gone with it");

  owed.Created(0, false, "Hero003");
  check(owed.Owes(0, "Hero003"), "the hero played before does not get the new hero's save");

  std::printf("save_owed_create: %s\n", failed == 0 ? "passed" : "FAILED");
  return failed == 0 ? 0 : 1;
}
