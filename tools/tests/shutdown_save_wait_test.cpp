// A quit waits for a save that is being written, and only for that (src/hostcore/include/shutdown_save_wait.h).
// Build: c++ -std=c++20 -I src/hostcore/include tools/tests/shutdown_save_wait_test.cpp && ./a.out

#undef NDEBUG
#include <cassert>
#include <cstdio>
#include <thread>

#include "shutdown_save_wait.h"

using namespace std::chrono_literals;
using refii::hostcore::WaitForSave;

int main() {
  int pumped = 0;
  const auto pump = [&] {
    ++pumped;
    std::this_thread::sleep_for(1ms);
  };

  // Nothing being saved: not one turn of waiting.
  assert(WaitForSave([] { return false; }, pump));
  assert(pumped == 0);

  // A save that takes a while is waited for to its end, and the UI thread is pumped meanwhile.
  const auto start = std::chrono::steady_clock::now();
  const auto writing = [&] { return std::chrono::steady_clock::now() - start < 60ms; };
  assert(WaitForSave(writing, pump));
  assert(std::chrono::steady_clock::now() - start >= 60ms);
  assert(pumped > 0);

  // One that never ends is given up.
  assert(!WaitForSave([] { return true; }, pump, 30ms));

  std::puts("shutdown_save_wait: ok");
}
