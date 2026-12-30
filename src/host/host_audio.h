// refii - host-owned audio output
//
// Godot owns audio, exactly as it owns the window, input and the world. This is the seam
// the guest plays through: its mixer submits a finished 5.1 frame, we queue it for Godot,
// and Godot's consumption of that frame is what lets the guest mix the next one.
//
// That last clause is the whole design. The guest's audio clock is not a timer — it is
// the output device's consumption rate. One credit per frame consumed wakes the runtime's
// audio worker, which re-enters the guest's own render-driver callback, which mixes and
// submits again. With the SDK's audio system that credit comes from the thread of an SDL
// device it opens itself. Here it comes from Godot, which is why Godot ends up owning the
// guest's audio timeline and not merely its speakers.
//
// It takes the place of the SDK's whole audio module (rexapu) rather than being a driver
// inside it: that module mixes on the device's demand and plays silence for a frame the
// guest has not made yet, which is a second clock between the guest and Godot.

#pragma once

#include <cstdint>
#include <mutex>

#include <rex/apu/audio_system.h>
#include <rex/module.h>
#include <rex/logging/logger.h>
#include <rex/settings_registry.h>

namespace refii::host {

/// The audio system of the hosted guest. Deliberately thin: the queue, the pacing and the
/// counters live in refii_runtime so that the host bridge — a different library — reads the
/// same state this writes.
class HostAudioSystem final : public rex::apu::IAudioSystem {
public:
    HostAudioSystem() = default;
    ~HostAudioSystem() override = default;

    rex::apu::AudioSettings& GetSettings() override { return settings_; }

    [[nodiscard]] rex::Result<rex::apu::AudioStreamID> OpenStream(
        rex::MoveOnlyFunction<void()> on_frame_played) override;
    void CloseStream(rex::apu::AudioStreamID stream) override;
    [[nodiscard]] rex::Result<void> Submit(rex::apu::AudioStreamID stream,
                                           rex::apu::AudioFrame frame) override;

    /// Six, always: the guest is told of a 5.1 console, as it always was, and the fold to
    /// what the player's device has happens at Godot's end.
    uint32_t GetOutputChannels() const override { return rex::apu::kAudioFrameChannels; }

    rex::apu::AudioStats GetStats() const override;

    /// Nothing here: whether the game is heard without focus is Godot's to decide.
    void SetFocused(bool) override {}

private:
    struct Stream {
        bool open = false;
        uint32_t generation = 0;
        rex::MoveOnlyFunction<void()> on_frame_played;
    };

    /// Credits the guest for frames Godot has taken. Installed into refii_runtime as a plain
    /// function pointer so the state library needs no knowledge of this type.
    static void CreditFrames(void* context, uint32_t frames);

    /// Calls the stream's callback `frames` times, if `generation` still names it.
    void Credit(uint32_t index, uint32_t generation, uint32_t frames);

    /// Periodically writes the frame counters to the GUEST LOG, which is a file and
    /// therefore survives; Godot's stdout has been truncated before the in-game section on
    /// every run so far, taking the only numbers worth reading with it.
    void ReportHealth();

    rex::apu::AudioSettings settings_;

    /// Held over the callbacks, so CloseStream returns after the last one.
    mutable std::mutex mutex_;
    Stream streams_[kMaxStreams];
    uint32_t next_generation_ = 1;

    /// The stream that owns the ring and the clock, or kMaxStreams. The guest registers one
    /// render-driver client, but if a second ever appeared it would find the sink taken; it
    /// is then credited for its own frames at once and plays nothing, so it runs silently
    /// rather than stalling behind a ring it can never drain.
    uint32_t owner_ = kMaxStreams;

    uint64_t frames_submitted_ = 0;
};

/// Serves HostAudioSystem in place of the SDK's audio module.
class HostAudioModule final : public rex::Module {
public:
    REX_MODULE_NAME("refii_host_audio")
    REX_SERVES_FROM(system_, ::rex::apu::IAudioSystem)
    REX_NEEDS(::rex::ISettingsRegistry, ::rex::ILogger)

    [[nodiscard]] rex::Result<void> Connect(rex::IInterfaceFactory& factory) override;
    void Disconnect() override;

private:
    HostAudioSystem system_;
    rex::ISettingsRegistry* settings_ = nullptr;
    rex::ILogger* logger_ = nullptr;
};

}  // namespace refii::host
