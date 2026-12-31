// How much of the guest's mixed sound waits for the output, and when it has to be more.
//
// The guest makes one frame (256 samples) per credit, and the kernel gives it a fixed number of
// credits at the start (`apu.max_queued_frames`, 8). So at most 8 frames, 2048 samples, ever wait.
// A device that asks for more than that at once finds the rest missing in every period: silence
// at a steady rhythm, which is heard as crackling. Both classes are pure; core/audio_state.cpp
// and the output stage (hostcore/src/godot_audio_effect.cpp) hold one each.
#pragma once

#include <algorithm>
#include <array>
#include <cstdint>
#include <functional>

namespace refii::vfs {

/// Decides how many credits go to the guest at one moment.
///
/// THE KERNEL'S SEMAPHORE HOLDS NO MORE THAN ITS STARTING CREDITS: one given past that is lost
/// for good. Credits given are therefore never more than frames submitted, whatever the starting
/// number is; the rest stays owed and goes out as the guest submits. Without a reserve every
/// frame taken is credited at once, as before. A smaller reserve is reached by crediting nothing
/// for the first frames taken: nothing that waits is dropped. Callers synchronise.
class AudioCredits {
 public:
  void Reset(uint32_t reserve) {
    submitted_ = 0;
    given_ = 0;
    owed_ = reserve;
    withheld_ = 0;
  }

  /// Each of these returns the credits to give now.
  uint32_t Submitted(uint32_t frames) {
    submitted_ += frames;
    return Take();
  }
  uint32_t Consumed(uint32_t frames) {
    const uint64_t kept = std::min<uint64_t>(withheld_, frames);
    withheld_ -= kept;
    owed_ += frames - kept;
    return Take();
  }
  uint32_t AddReserve(uint32_t frames) { return Consumed(frames); }

  void DropReserve(uint32_t frames) {
    const uint64_t unpaid = std::min<uint64_t>(owed_, frames);
    owed_ -= unpaid;
    withheld_ += frames - unpaid;
  }

 private:
  uint32_t Take() {
    const uint64_t now = std::min(owed_, submitted_ - given_);
    owed_ -= now;
    given_ += now;
    return static_cast<uint32_t>(now);
  }

  uint64_t submitted_ = 0;
  uint64_t given_ = 0;
  uint64_t owed_ = 0;
  uint64_t withheld_ = 0;  ///< Frames still to be taken without a credit.
};

/// Recognises a device that asks for more at once than the guest's frames can cover.
///
/// Godot mixes in steps of 512 samples. A driver with a larger period runs the steps for it back
/// to back; those are one burst. An ordinary device that catches up after a stall also makes one
/// large burst, so a single burst says nothing: what the device asks for is the size that at least
/// half of the last `kBursts` reach. Only when that is more than the guest's frames cover, and
/// frames were missing twice within `kMemoryUsec`, does the reserve grow. It follows the device's
/// request down again once that has been smaller for `kShrinkUsec`.
class AudioBurstMeter {
 public:
  static constexpr uint32_t kSamplesPerFrame = 256;
  static constexpr uint32_t kSamplesPerSecond = 48000;
  /// What the guest's own credits cover: the SDK's default of `apu.max_queued_frames`.
  static constexpr uint32_t kGuestFrames = 8;
  /// Beyond the burst itself: the resampler reads two samples ahead, and the guest needs a moment.
  static constexpr uint32_t kSpareFrames = 2;
  static constexpr uint32_t kMaxReserve = 40;
  static constexpr uint32_t kBursts = 8;
  static constexpr uint64_t kSameBurstUsec = 4000;
  static constexpr uint64_t kMemoryUsec = 2'000'000;
  static constexpr uint64_t kShrinkUsec = 5'000'000;

  /// One mix step: when it ran, the guest samples it used, and whether any were missing.
  /// Returns the reserve wanted in frames.
  uint32_t Step(uint64_t now_usec, uint32_t samples, bool short_of_frames) {
    // A step of a 192 kHz device lasts under 3 ms: half its own length parts it from the next.
    const uint64_t apart = std::min<uint64_t>(kSameBurstUsec, samples * 500'000ull / kSamplesPerSecond);
    if (burst_samples_ != 0 && now_usec - last_step_usec_ > apart) {
      BurstOver(last_step_usec_);
    }
    last_step_usec_ = now_usec;
    burst_samples_ += samples;
    burst_short_ = burst_short_ || short_of_frames;
    return reserve_;
  }

 private:
  void BurstOver(uint64_t now_usec) {
    bursts_[next_burst_] = (burst_samples_ + kSamplesPerFrame - 1) / kSamplesPerFrame;
    next_burst_ = (next_burst_ + 1) % kBursts;
    const bool large_and_short = burst_short_ && burst_samples_ > (kGuestFrames - 1) * kSamplesPerFrame;
    burst_samples_ = 0;
    burst_short_ = false;

    std::array<uint32_t, kBursts> sorted = bursts_;
    std::ranges::sort(sorted, std::ranges::greater{});
    const uint32_t frames = sorted[kBursts / 2 - 1];
    const uint32_t wanted =
        frames < kGuestFrames ? 0 : std::min(frames + kSpareFrames - kGuestFrames, kMaxReserve);

    if (large_and_short) {
      const bool repeated = last_short_usec_ != 0 && now_usec - last_short_usec_ <= kMemoryUsec;
      last_short_usec_ = now_usec;
      if (repeated && wanted > reserve_) {
        reserve_ = wanted;
      }
    }

    if (wanted >= reserve_) {
      smaller_since_usec_ = 0;
      return;
    }
    if (smaller_since_usec_ == 0) {
      smaller_since_usec_ = now_usec;
      largest_since_ = 0;
    }
    largest_since_ = std::max(largest_since_, wanted);
    if (now_usec - smaller_since_usec_ >= kShrinkUsec) {
      reserve_ = largest_since_;
      smaller_since_usec_ = 0;
    }
  }

  std::array<uint32_t, kBursts> bursts_{};  ///< The last bursts, in frames.
  uint32_t next_burst_ = 0;
  uint64_t last_step_usec_ = 0;
  uint64_t last_short_usec_ = 0;
  uint64_t smaller_since_usec_ = 0;  ///< Since when the device asks for less; 0 when it does not.
  uint32_t largest_since_ = 0;       ///< The most it wanted since then.
  uint32_t burst_samples_ = 0;
  uint32_t reserve_ = 0;
  bool burst_short_ = false;
};

}  // namespace refii::vfs
