// The titles' save writers and a save the disk refused (src/runtime/include/core/save_refused.h).
// clang++ -std=c++20 -Isrc/runtime/include tools/tests/save_refused_test.cpp && ./a.out

#include <cstdio>

#include "core/save_refused.h"

static int g_refused = 0;
static int g_told = 0;

extern "C" int32_t RefiiContentTakeSaveFailure() {
  const int refused = g_refused;
  g_refused = 0;
  return refused;
}
void refii_bridge_mod_event_post(int32_t kind, const char*, size_t length) {
  g_told += kind == refii::saves::kHostSaveRefusedKind && length == 0 ? 1 : 100;
}

int main() {
  int failed = 0;
  const auto check = [&](bool good, const char* what) {
    if (!good) {
      std::printf("FAILED: %s\n", what);
      ++failed;
    }
  };
  using namespace refii::saves;
  check(ReallyWritten(true) && g_told == 0, "a good save is a good save");
  check(!ReallyWritten(false) && g_told == 0, "the game's own reasons not to save are not told");
  g_refused = 1;
  check(!ReallyWritten(true) && g_told == 1, "a flush that failed after the writer's last check");
  g_refused = 1;
  check(!ReallyWritten(false) && g_told == 2, "a write that failed");
  check(ReallyWritten(true) && g_told == 2, "the next good save says nothing");
  g_refused = 1;
  ForgetRefusals();
  check(ReallyWritten(true) && g_told == 2, "a refused load before the save is not the save's");
  std::printf("%s\n", failed ? "save_refused_test: FAILED" : "save_refused_test: ok");
  return failed;
}
