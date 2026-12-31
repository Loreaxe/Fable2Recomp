// How much of the guest's mixed sound waits for the output, and when it has to be more.
//
// The guest makes one frame (256 samples) per credit, and the kernel gives it a fixed number of
// credits at the start (`apu.max_queued_frames`, 8). So at most 8 frames, 2048 samples, ever wait.
// A device that asks for more than that at once finds the rest missing in every period: silence
// at a steady rhythm, which is heard as crackling. Both classes are pure; core/audio_state.cpp
// and the output stage (hostcore/src/godot_audio_effect.cpp) hold one each.
#pragma once

#include <algorithm>
#include <cstdint>

namespace refii::vfs {

/// Decides how many credits go to the guest at one moment.
///
/// THE KERNEL'S SEMAPHORE HOLDS NO MORE THAN ITS STARTING CREDITS: one given past that is lost
/// for good. Credits given are therefore never more than frames submitted, whatever the starting
/// number is; the rest stays owed and goes out as the guest submits. Without a reserve every
/// frame taken is credited at once, as before. Callers synchronise.
class AudioCredits {
 public:
  void Reset(uint32_t reserve) {
    submitted_ = 0;
    given_ = 0;
    owed_ = reserve;
  }

  /// Each of these returns the credits to give now.
  uint32_t Submitted(uint32_t frames) {
    submitted_ += frames;
    return Take();
  }
  uint32_t Consumed(uint32_t frames) {
    owed_ += frames;
    return Take();
  }
  uint32_t AddReserve(uint32_t frames) { return Consumed(frames); }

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
};

/// Recognises a device that asks for more at once than the guest's frames can cover.
///
/// Godot mixes in steps of 512 samples. A driver with a larger period runs the steps for it back
/// to back; those are one burst. Only a burst that is large AND came up short counts, and only
/// the second one within `kMemoryUsec`: a guest that is late (a level load) leaves a small device
/// short too, and more delay would not help there. So an ordinary device keeps the delay it has.
class AudioBurstMeter {
 public:
  static constexpr uint32_t kSamplesPerFrame = 256;
  /// What the guest's own credits cover: the SDK's default of `apu.max_queued_frames`.
  static constexpr uint32_t kGuestFrames = 8;
  /// Beyond the burst itself: the resampler reads two samples ahead, and the guest needs a moment.
  static constexpr uint32_t kSpareFrames = 2;
  static constexpr uint32_t kMaxReserve = 40;
  static constexpr uint64_t kSameBurstUsec = 4000;
  static constexpr uint64_t kMemoryUsec = 2'000'000;

  /// One mix step: when it ran, the guest samples it used, and whether any were missing.
  /// Returns the reserve wanted in frames; it only grows.
  uint32_t Step(uint64_t now_usec, uint32_t samples, bool short_of_frames) {
    if (now_usec - last_step_usec_ > kSameBurstUsec) {
      burst_samples_ = 0;
      burst_short_ = false;
      burst_counted_ = false;
    }
    last_step_usec_ = now_usec;
    burst_samples_ += samples;
    burst_short_ = burst_short_ || short_of_frames;

    // The device's period is known once the burst is over; until then the largest seen counts.
    const uint32_t frames = (burst_samples_ + kSamplesPerFrame - 1) / kSamplesPerFrame;
    if (!burst_short_ || frames < kGuestFrames) {
      return reserve_;
    }
    if (!burst_counted_) {
      burst_counted_ = true;
      repeated_ = last_short_usec_ != 0 && now_usec - last_short_usec_ <= kMemoryUsec;
      last_short_usec_ = now_usec;
    }
    if (repeated_) {
      reserve_ = std::max(reserve_, std::min(frames + kSpareFrames - kGuestFrames, kMaxReserve));
    }
    return reserve_;
  }

 private:
  uint64_t last_step_usec_ = 0;
  uint64_t last_short_usec_ = 0;
  uint32_t burst_samples_ = 0;
  uint32_t reserve_ = 0;
  bool burst_short_ = false;
  bool burst_counted_ = false;
  bool repeated_ = false;
};

}  // namespace refii::vfs
