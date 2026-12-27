// A refused save's event on its whole native way: the title's save writer (core/save_refused.h), the real
// refii_bridge_mod_event_post and what RefiiHostDrainModEvents hands to Godot (host_exports.cpp only calls
// DrainEventsForHost). save_refused_test.cpp puts its own function in the bridge's place and cannot see this.
// clang++ -std=c++20 -Isrc/runtime/include tools/tests/save_refused_event_test.cpp src/runtime/src/core/mod_values.cpp && ./a.out

#include <cstdio>
#include <string>

#include "core/mod_values.h"
#include "core/save_refused.h"

static int g_refused = 0;

extern "C" int32_t RefiiContentTakeSaveFailure() {
  const int refused = g_refused;
  g_refused = 0;
  return refused;
}

static std::string Drained() {
  char text[256];
  return std::string(text, refii::mods::DrainEventsForHost(text, sizeof(text)));
}

int main() {
  int failed = 0;
  const auto check = [&](const std::string& got, const std::string& wanted, const char* what) {
    if (got != wanted) {
      std::printf("FAILED: %s: \"%s\"\n", what, got.c_str());
      ++failed;
    }
  };

  g_refused = 1;
  refii::saves::ReallyWritten(true);
  check(Drained(), "1008\t\n", "a refused save reaches Godot");
  refii::saves::ReallyWritten(true);
  check(Drained(), "", "a good save says nothing");

  refii_bridge_mod_event_post(1008, nullptr, 0);
  refii_bridge_mod_event_post(1007, "a=1", 3);
  refii_bridge_mod_event_post(1008, "", 0);
  check(Drained(), "1008\t\n1007\ta=1\n1008\t\n", "no fields, fields and an empty text, in order");
  refii_bridge_mod_event_post(1008, nullptr, 4);
  check(Drained(), "", "a null pointer with a length is refused");
  refii_bridge_mod_event_post(-1, nullptr, 0);
  refii_bridge_mod_event_post(3, nullptr, 0);
  check(Drained(), "", "a kind nobody asked for is not posted");

  std::printf("%s\n", failed ? "save_refused_event_test: FAILED" : "save_refused_event_test: ok");
  return failed;
}
