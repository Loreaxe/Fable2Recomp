// refii - the one load of a level's "engine_data", and a second level load that arrives during it.
//
// Both games keep ONE load of engine_data for all views: a step word (kIdle to kDone), the open
// stream and the index of the atlas page it made. A view's own loader starts it by adding one to the
// step word, without a look at what is there, and then waits for it. Every frame the 3D Engine reads
// its command stream and right after it takes the load one step on.
//
// A new level load drops the view's loader from that command stream. The drop frees every atlas page
// and empties the slots, but leaves the load's step word as it was:
//   at kWaitPage the next step follows the emptied slot (Fable 2 title update 1, 0x82AAF190: a read
//     at 0x38) and the game stops;
//   at any other step the next loader's "add one" moves a load on that is not its own, and from
//     kDone it goes past the end, where nothing sets it back and the game preloads for ever.
// So a drop also ends the load. No build has a function that cancels it: a failed step sets the step
// word back inline. But the game's own AdvanceLoad only adds one to the step, and its StepLoad at kDone
// only sets the step and its time stamp back, so the two end the load from every step (End below)
// without a look at the page or the file. A stream that is still open is released through its own
// function; its pointer is cleared by hand, as the game does it inline within kParse. The addresses:
//                         Fable 2 TU1   disc         Fable 3 TU3   disc
//   step of the load      0x82A51A60   0x82A50EF0    0x82C90D60   0x82C5C600
//   on to the next step   0x82A51BA0   0x82A51030    0x82C90E90   0x82C5C730
//   the loader's drop     0x82AB9708   0x82AA9438    0x82D0A0E8   0x82CD7820
//   step word             0x83496E34   0x83496C74    0x83597344   0x83556844
//   stream                0x8349FA14   0x8349F7EC    0x835A0958   0x8355FD38
#pragma once

#include <cstdint>
#include <cstdlib>

namespace refii::engine_data {

enum Step : uint32_t { kIdle = 0, kOpen = 1, kWaitFile = 2, kParse = 3, kWaitPage = 4, kDone = 5 };

/// The step a view's loader (+4) stands at while it waits for engine_data.
inline constexpr uint32_t kFable2LoaderWaits = 3;
inline constexpr uint32_t kFable3LoaderWaits = 2;

/// Whether dropping a loader at `loader_step` ends the load at `load_step`. It does when the load is
/// that loader's, and at kWaitPage for any loader, because every drop empties the page's slot. Past
/// kDone nothing of the game's sets the step back; with this rule no drop leads there.
constexpr bool DropEndsLoad(uint32_t loader_step, uint32_t loader_waits, uint32_t load_step) {
  return load_step != kIdle && load_step <= kDone &&
         (loader_step == loader_waits || load_step == kWaitPage);
}

/// Whether the load holds an open stream: opened by kOpen, released by the game within kParse.
constexpr bool HoldsStream(uint32_t load_step) { return load_step == kWaitFile || load_step == kParse; }

/// Ends the load at `load_step` (kOpen to kDone) with the game's own two functions: on to kDone, then
/// the step that sets the load back to kIdle.
template <typename Advance, typename StepLoad>
constexpr void End(uint32_t load_step, Advance&& advance, StepLoad&& step_load) {
  for (; load_step < kDone; ++load_step) {
    advance();
  }
  step_load();
}

/// For tests: REFII_HOLD_ENGINE_DATA=<step>:<milliseconds> keeps every load that long at one step, so
/// that a second level load falls into it for certain. Unset, nothing is held.
class Hold {
 public:
  constexpr Hold() = default;
  constexpr Hold(uint32_t step, int64_t milliseconds) : step_(step), milliseconds_(milliseconds) {}

  static Hold FromText(const char* text) {
    if (text == nullptr) {
      return {};
    }
    char* end = nullptr;
    const unsigned long step = std::strtoul(text, &end, 10);
    if (step < kOpen || step > kDone || *end != ':') {
      return {};
    }
    const long milliseconds = std::strtol(end + 1, nullptr, 10);
    return milliseconds > 0 ? Hold(static_cast<uint32_t>(step), milliseconds) : Hold();
  }

  constexpr bool Set() const { return milliseconds_ > 0; }

  /// Asked before every step; true leaves the load where it is.
  constexpr bool Keeps(uint32_t load_step, int64_t now_ms) {
    if (!Set() || load_step != step_) {
      since_ms_ = -1;
      return false;
    }
    if (since_ms_ < 0) {
      since_ms_ = now_ms;
    }
    return now_ms - since_ms_ < milliseconds_;
  }

 private:
  uint32_t step_ = kIdle;
  int64_t milliseconds_ = 0;
  int64_t since_ms_ = -1;
};

}  // namespace refii::engine_data
