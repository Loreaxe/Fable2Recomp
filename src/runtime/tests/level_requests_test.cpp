// refii - level changes asked for while another runs (core/level_requests.h) against a model of the
// games' mode stack: only the top mode runs, a request pushes at once. Header-only, no guest. Exits
// non-zero on the first difference.

#include <cstdio>
#include <string>
#include <vector>

#include "core/level_requests.h"

using namespace refii::level_requests;

namespace {

constexpr uint32_t kPlay = 0u;
constexpr uint32_t kMenu = 1u;
constexpr uint32_t kLastStep = 9u;

struct Mode {
  uint32_t type;
  uint32_t step;
  std::string level;
};

struct Game {
  explicit Game(bool with_rule = true) : rule(with_rule) {}

  using Answer = Waiting<std::string>::Answer;

  bool rule;
  uint32_t stack = 0x40001000u;
  std::vector<Mode> modes{{kPlay, 0u, ""}};
  Waiting<std::string> waiting;
  std::string loaded;  // the levels in the order they were finished
  int asked = 0;       // requests that reached the game's function
  int cut_off = 0;     // changes pushed over one that had begun
  size_t dropped = 0;

  bool AnyRuns() const {
    for (const Mode& mode : modes) {
      if (Runs(mode.type, mode.step)) {
        return true;
      }
    }
    return false;
  }
  void Push(const std::string& level) {
    ++asked;
    cut_off += AnyRuns() ? 1 : 0;
    modes.push_back({kLevelChange, kNotBegun, level});
  }
  Answer Ask(const std::string& level) {
    const Answer answer = rule ? waiting.Ask(stack, AnyRuns(), level, [this](const std::string& kept) { Push(kept); })
                               : Answer::kGoOn;
    if (answer == Answer::kGoOn) {
      Push(level);
    }
    return answer;
  }
  /// One tick: the pump first, then the top mode.
  void Tick() {
    dropped += waiting.Tick(stack, AnyRuns(), [this](const std::string& kept) { Push(kept); });
    Mode& top = modes.back();
    if (top.type == kLevelChange && ++top.step > kLastStep) {
      loaded += top.level;
      modes.pop_back();
    }
  }
  void Ticks(int count) {
    for (int i = 0; i < count; ++i) {
      Tick();
    }
  }
  /// The game leaves this stack for another (0: none).
  void Leave(uint32_t next) {
    stack = next;
    modes = {{kPlay, 0u, ""}};
  }
  bool Rests() const { return modes.size() == 1u && waiting.Empty(); }
};

/// A co-op host and its joiner, as both games' code has it: the host's change orders the joiner's load in
/// step 2, reports its arrival in step 6 and waits in step 8 for the joiner, whose own waits in step 4.
/// Fable 3's joiner takes a change on top of its stack off before the ordered one, Fable 2's does not.
struct Session {
  Session(bool rule, bool joiner_replaces) : replaces(joiner_replaces), host(rule), joiner(false) {}

  bool replaces;

  Game host;
  Game joiner;  // its requests are never kept
  bool arrived = false;
  bool ready = false;

  void Tick() {
    const Mode top = host.modes.back();
    if (top.type != kLevelChange || top.step != 8u || ready) {
      host.Tick();
      const Mode& now = host.modes.back();
      if (now.type == kLevelChange && now.step == 2u) {
        arrived = ready = false;
        if (replaces && joiner.modes.back().type == kLevelChange) {
          joiner.modes.pop_back();
        }
        joiner.Ask(now.level);
      }
      arrived |= now.type == kLevelChange && now.step == 6u;
    }
    const Mode& theirs = joiner.modes.back();
    if (theirs.type != kLevelChange || theirs.step != 4u || arrived) {
      joiner.Tick();
      ready |= joiner.modes.back().type == kLevelChange && joiner.modes.back().step == kLastStep;
    }
  }
};

int g_failed = 0;

void Check(bool ok, const char* what, uint32_t at = 0u) {
  if (!ok) {
    std::printf("level_requests: FAILED %s (%X)\n", what, at);
    ++g_failed;
  }
}

}  // namespace

int main() {
  // Two in one tick, as the game's own scripts ask: the same as without the rule, the later one first.
  for (const bool rule : {false, true}) {
    Game game(rule);
    game.Ask("a");
    game.Ask("b");
    Check(game.asked == 2 && game.waiting.Empty(), "a pair in one tick is not kept");
    game.Ticks(40);
    Check(game.loaded == "ba" && game.cut_off == 0 && game.Rests(), "a pair in one tick keeps its order");
  }

  // One more at every step of a running change.
  for (uint32_t at = kNotBegun; at <= kLastStep; ++at) {
    for (const bool rule : {false, true}) {
      Game game(rule);
      game.Ask("a");
      while (game.modes.back().step != at) {
        game.Tick();
      }
      game.Ask("b");
      const bool begun = at > kNotBegun;
      Check(game.asked == (rule && begun ? 1 : 2), "a request during a change is kept", at);
      game.Ticks(60);
      Check(game.asked == 2 && game.Rests(), "it goes on once, and nothing is left", at);
      Check(game.cut_off == (!rule && begun ? 1 : 0), "only without the rule a change is cut off", at);
      Check(game.loaded == (rule && begun ? "ab" : "ba"), "the order", at);
    }
  }

  // Several while one runs reach the stack as the game would have put them. No newer one replaces an
  // older one, and the same level twice is two requests, as in the game.
  {
    Game game;
    game.Ask("a");
    game.Ticks(3);
    game.Ask("b");
    game.Tick();
    game.Ask("c");
    game.Ask("c");
    game.Ticks(80);
    Check(game.loaded == "accb" && game.cut_off == 0 && game.asked == 4 && game.Rests(), "several that wait");
  }

  // Asked after the change has ended and before the next tick: the one that waited still goes first.
  {
    Game game;
    game.Ask("a");
    game.Ticks(3);
    game.Ask("b");
    while (game.modes.size() > 1u) {
      game.Tick();
    }
    game.Ask("c");
    Check(game.asked == 3 && game.modes.size() == 3u && game.modes[1].level == "b" && game.modes[2].level == "c",
          "the older one goes first");
    game.Ticks(40);
    Check(game.loaded == "acb" && game.Rests(), "both are loaded");
  }

  // Another mode over the running change (a menu, the partner's pause).
  {
    Game game;
    game.Ask("a");
    game.Ticks(3);
    game.modes.push_back({kMenu, 0u, ""});
    game.Ask("b");
    game.Ticks(5);
    Check(game.asked == 1, "a change under a menu still runs");
    game.modes.pop_back();
    game.Ticks(40);
    Check(game.loaded == "ab" && game.cut_off == 0 && game.Rests(), "and the request goes on after it");
  }

  // The first change fails: it leaves the stack without having loaded anything.
  {
    Game game;
    game.Ask("a");
    game.Ticks(3);
    game.Ask("b");
    game.modes.pop_back();
    game.Ticks(20);
    Check(game.loaded == "b" && game.Rests(), "a failed change holds nothing back");
  }

  // Back to the title, or a save loaded: another stack, or none for a while.
  for (const uint32_t next : {0u, 0x40002000u}) {
    Game game;
    game.Ask("a");
    game.Ticks(3);
    game.Ask("b");
    game.Leave(next);
    game.Ticks(20);
    Check(game.asked == 1 && game.dropped == 1u && game.Rests(), "what waited ends with its game", next);
    game.Leave(0x40003000u);
    game.Ask("c");
    game.Ticks(20);
    Check(game.loaded == "c" && game.Rests(), "the next game loads its own", next);
  }
  // The next game asks before any tick has seen the change of stack.
  {
    Game game;
    game.Ask("a");
    game.Ticks(3);
    game.Ask("b");
    game.Leave(0x40002000u);
    game.Ask("c");
    game.Ticks(20);
    Check(game.loaded == "c" && game.asked == 2 && game.Rests(), "an old request does not reach the next game");
  }

  // A mod that asks on every tick: refused past the limit, and nothing is left at the end.
  {
    constexpr size_t kMost = Waiting<std::string>::kMost;
    Game game;
    game.Ask("a");
    game.Ticks(2);
    size_t refused = 0;
    for (size_t i = 0; i < kMost + 5u; ++i) {
      refused += game.Ask("b") == Game::Answer::kRefused ? 1u : 0u;
    }
    Check(refused == 5u, "the limit");
    game.Ticks(400);
    Check(game.asked == 1 + static_cast<int>(kMost) && game.cut_off == 0 && game.Rests(), "all within it go on");
  }

  // A co-op host that asks again at every step of its change, also while the joiner waits for it, with
  // the joiner of either game.
  for (uint32_t at = 2u; at <= kLastStep; ++at) {
    for (const bool rule : {false, true}) {
      for (const bool replaces : {false, true}) {
        Session both(rule, replaces);
        both.host.Ask("a");
        for (int i = 0; i < 60 && both.host.modes.back().step != at; ++i) {
          both.Tick();
        }
        both.host.Ask("b");
        for (int i = 0; i < 200; ++i) {
          both.Tick();
        }
        if (rule) {
          Check(both.host.Rests() && both.joiner.Rests(), "host and joiner do not wait for each other", at);
          Check(both.host.loaded == "ab" && both.joiner.loaded == "ab", "both load both, in order", at);
          Check(both.host.cut_off == 0 && both.joiner.cut_off == 0, "neither load is cut off", at);
        } else {
          Check(both.host.cut_off == 1, "let through, the host's own load is cut off", at);
          Check(!replaces || both.joiner.cut_off == 0, "Fable 3's joiner has none cut off", at);
          Check(replaces || at != 5u || both.joiner.cut_off == 1, "Fable 2's joiner has its load cut off", at);
        }
      }
    }
  }

  if (g_failed == 0) {
    std::printf("level_requests: ok\n");
  }
  return g_failed == 0 ? 0 : 1;
}
