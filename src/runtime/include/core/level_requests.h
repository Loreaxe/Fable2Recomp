// refii - a level change that is asked for while another one runs, and waits for it.
//
// Both games keep a stack of game modes and run only the one on top. A level change is a mode of type 4;
// a request pushes it at once, without a look at what is there. The game's own callers cannot ask while
// one runs: scripts, doors and the map stand still under it. Our own can: the developer menu, a mod's Lua
// and the debug channel run on every tick. A second change pushed over a running one leaves the first
// half done, which has stopped Fable 2 in its physics step and has lost the whole 3D scene.
//
// So such a request is kept until no level change runs, and then goes on through the game's own function.
// A change still in its first step has touched nothing, and the game itself asks for two in one script
// tick (Fable 2's Knothole Island: Layers.ActivateScenario, then Debug.LoadLevel); it runs the later one
// first. Those are not kept. The game never replaces a request by a newer one, so neither does this: all
// that wait go on together, in the order they were asked for, and end up on the stack as the game would
// have put them.
//
// What waits belongs to one stack. When the game leaves it (a save loaded, the title), it is dropped.
//
// ON A CO-OP HOST requests are kept too, also while a joiner waits. Read in both games' code, not yet
// played: a running change on the host tells the joiner to load, tells it when the host has arrived, and
// then waits for the joiner to report ready. The joiner waits only for that arrival, and all three belong
// to the change that runs. Keeping the next request stops none of them, so the two cannot wait for each
// other through it. If the joiner never reports, the host's own change does not end either; what waits
// then goes when the game is left.
//
// Let through, a second load order would reach a joiner that still loads. What that does is not the same:
//   - Fable 2's joiner (0x11A) pushes the second change over the running one, which leaves that half done.
//   - Fable 3's joiner (0xF1, TU3 sub_82375C78) is made for it: a level change on top of its stack is taken
//     off (0x82376528..0x82376540) before the new one is asked for, and the byte that 0xF5 sets is cleared
//     on its machine (0x823765D8). Its own load is not the reason to keep the host's request.
// For both the host's half remains: its running change is cut into like any other, and a report the joiner
// has already sent for the first load may be taken for the second. Whether the host tells the two apart
// was not read. So keeping is the careful choice in Fable 3, not a proven need.
//
//                          Fable 2 TU1   disc         Fable 3 TU3   disc
//   request a change       0x82350B20   0x8234AAC8    0x8235D3C8   0x82354F60
//   its step (mode +0x2C, 1 set by the constructor)
#pragma once

#include <cstddef>
#include <cstdint>
#include <utility>
#include <vector>

namespace refii::level_requests {

/// What a level change answers when its type is asked for (its vtable slot 1), in all four builds.
inline constexpr uint32_t kLevelChange = 4u;
inline constexpr uint32_t kTypeSlot = 1u;
/// Where a level change keeps its step. READ DIRECTLY, because no function of the game answers it: only
/// the constructor and the change's own update write it, inline. Without it a change that has begun
/// cannot be told from one that has not, and the game's own pairs would be taken apart.
inline constexpr uint32_t kStepOffset = 0x2Cu;
inline constexpr uint32_t kNotBegun = 1u;

/// Whether a mode on the stack is a level change that has begun.
constexpr bool Runs(uint32_t type, uint32_t step) { return type == kLevelChange && step > kNotBegun; }

/// The requests that wait. Used on the game's tick thread only.
template <typename Request>
class Waiting {
 public:
  /// A mod may ask on every tick; past this many a request is refused.
  static constexpr size_t kMost = 16u;

  enum class Answer { kGoOn, kKept, kRefused };

  /// A request on `stack`. kGoOn: the caller lets it through now; any that waited have gone before it.
  template <typename Issue>
  Answer Ask(uint32_t stack, bool runs, Request request, Issue&& issue) {
    Leave(stack);
    if (stack == 0u) {
      return Answer::kGoOn;
    }
    if (!runs) {
      GoOn(issue);
      return Answer::kGoOn;
    }
    if (waiting_.size() >= kMost) {
      return Answer::kRefused;
    }
    waiting_.push_back(std::move(request));
    return Answer::kKept;
  }

  /// Every tick: lets all go on once nothing runs. Returns how many were dropped with their stack.
  template <typename Issue>
  size_t Tick(uint32_t stack, bool runs, Issue&& issue) {
    const size_t dropped = Leave(stack);
    if (!runs) {
      GoOn(issue);
    }
    return dropped;
  }

  bool Empty() const { return waiting_.empty(); }

 private:
  size_t Leave(uint32_t stack) {
    if (stack == stack_) {
      return 0u;
    }
    const size_t dropped = waiting_.size();
    waiting_.clear();
    stack_ = stack;
    return dropped;
  }

  template <typename Issue>
  void GoOn(Issue&& issue) {
    std::vector<Request> going;
    going.swap(waiting_);
    for (const Request& request : going) {
      issue(request);
    }
  }

  uint32_t stack_ = 0u;
  std::vector<Request> waiting_;
};

}  // namespace refii::level_requests
