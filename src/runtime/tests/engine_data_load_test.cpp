// refii - the engine_data load (core/engine_data_load.h) against a model of the game's own steps:
// a second level load is dropped into the first at every step, with the rule and without it.
// Header-only, no guest. Exits non-zero on the first difference.

#include <cstdio>
#include <initializer_list>

#include "core/engine_data_load.h"

using namespace refii::engine_data;

namespace {

/// The load and one view's loader as the four builds have them.
struct Game {
  uint32_t waits;  // the loader's step while engine_data loads
  bool rule;
  uint32_t load = kIdle;
  uint32_t loader = 0;
  bool page = false;
  int streams_open = 0;
  bool stream = false;
  bool file_read = false;
  bool crashed = false;

  void StartLoader() {
    Drop();
    loader = waits;  // the loader's step before it: `++load`, whatever it is
    ++load;
  }
  void Drop() {
    const uint32_t loader_step = loader;
    page = false;
    loader = 0;
    if (rule && DropEndsLoad(loader_step, waits, load)) {
      if (HoldsStream(load) && stream) {
        stream = false;
        --streams_open;
      }
      End(load, [this] { ++load; }, [this] { Step(); });
    }
  }
  /// One frame's step; true when the loader waits no longer.
  void Step() {
    uint32_t answer = 0;
    switch (load) {
      case kIdle: answer = 1; break;
      case kOpen:  // an older stream is overwritten, not released
        stream = true;
        file_read = false;
        ++streams_open;
        ++load;
        break;
      case kWaitFile:
        crashed |= !stream;
        file_read = true;
        ++load;
        break;
      case kParse:
        crashed |= !stream || !file_read;  // reads a file that is not there yet
        if (stream) {
          stream = false;
          --streams_open;
        }
        page = true;
        ++load;
        break;
      case kWaitPage: crashed |= !page; ++load; break;
      case kDone: answer = 2; load = kIdle; break;
      default: answer = 1; break;  // past the end: nothing sets it back
    }
    if (answer != 0 && loader == waits) {
      loader = 0;
    }
  }
};

int g_failed = 0;

void Check(bool ok, const char* what, uint32_t waits, uint32_t at) {
  if (!ok) {
    std::printf("engine_data_load: FAILED %s (loader waits at %u, dropped at step %u)\n", what, waits, at);
    ++g_failed;
  }
}

Game SecondLoadAt(uint32_t waits, uint32_t at, bool rule) {
  Game game{waits, rule};
  game.StartLoader();
  while (game.load != at) {
    game.Step();
  }
  game.StartLoader();
  for (int frame = 0; frame < 16 && !game.crashed; ++frame) {
    game.Step();
  }
  return game;
}

// Another view's loader does not end a load that is not its own, unless it takes its page away.
static_assert(!DropEndsLoad(0u, kFable2LoaderWaits, kWaitFile) && DropEndsLoad(0u, kFable2LoaderWaits, kWaitPage));
static_assert(DropEndsLoad(3u, kFable2LoaderWaits, kOpen) && !DropEndsLoad(3u, kFable3LoaderWaits, kOpen));
static_assert(!DropEndsLoad(3u, kFable2LoaderWaits, kIdle) && !DropEndsLoad(3u, kFable2LoaderWaits, kDone + 1u));

}  // namespace

int main() {
  for (const uint32_t waits : {kFable2LoaderWaits, kFable3LoaderWaits}) {
    for (uint32_t at = kOpen; at <= kDone; ++at) {
      const Game with = SecondLoadAt(waits, at, true);
      Check(!with.crashed && with.load == kIdle && with.page && with.streams_open == 0, "with the rule", waits, at);
      const Game without = SecondLoadAt(waits, at, false);
      Check(without.crashed || without.load != kIdle || !without.page || without.streams_open != 0,
            "the model shows no fault without the rule", waits, at);
    }
  }

  // The fault that was seen: the load waits for its page, the drop empties the slot, the next step.
  Game seen{kFable2LoaderWaits, false};
  seen.StartLoader();
  while (seen.load != kWaitPage) {
    seen.Step();
  }
  seen.Drop();
  seen.Step();
  Check(seen.crashed, "the emptied page is not followed", kFable2LoaderWaits, kWaitPage);

  Hold hold = Hold::FromText("4:3000");
  Check(hold.Set() && !hold.Keeps(3, 100) && hold.Keeps(4, 200) && hold.Keeps(4, 3199) && !hold.Keeps(4, 3200) &&
            !hold.Keeps(4, 9000) && !hold.Keeps(5, 9001) && hold.Keeps(4, 9002),
        "the hold", 0, 4);
  Check(!Hold::FromText(nullptr).Set() && !Hold::FromText("").Set() && !Hold::FromText("4").Set() &&
            !Hold::FromText("9:100").Set() && !Hold::FromText("4:0").Set(),
        "a hold that is not one", 0, 0);

  if (g_failed == 0) {
    std::printf("engine_data_load: ok\n");
  }
  return g_failed == 0 ? 0 : 1;
}
