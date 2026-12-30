#include "host_audio.h"

#include <array>
#include <bit>

#include "core/rex_log.h"

#include "core/audio_state.h"

/// The kernel's audio code logs under this category and expects the audio module to have
/// added it.
REXLOG_TABLE(kHostAudioLog, apu)

namespace refii::host {

namespace {

/// How long the guest's audio thread will wait for Godot to take a frame before giving
/// up on it.
///
/// Generous on purpose. Any real Godot hitch — a level load, a shader compile — is well
/// under this, and during those we WANT the guest to wait, because waiting is what keeps
/// the simulation and the audio in step. Exceeding it means the consumer is absent
/// rather than late: no GameAudio node in the scene, or a shell that has gone away. In
/// that case the frame is dropped and the guest credited anyway, because a wedged audio
/// worker stalls NLHAudio at its packet cap and takes the game down with it.
constexpr uint32_t kConsumerTimeoutMs = 250;

/// How often the system reports its own health, in submitted frames. 1875 frames is 10
/// seconds at the guest's 187.5 Hz.
///
/// This exists because Godot's stdout is not a reliable record. Four runs in a row were
/// truncated before their in-game section, so the level-load window — the one case worth
/// measuring — was never visible. The guest log is a file and survives, so the numbers go
/// there too rather than only to a console that scrolls away.
constexpr uint64_t kHealthReportFrames = 1875;

static_assert(refii::vfs::kGuestAudioFloatsPerFrame == rex::apu::kAudioFrameSamples);

}  // namespace

rex::Result<rex::apu::AudioStreamID> HostAudioSystem::OpenStream(
    rex::MoveOnlyFunction<void()> on_frame_played) {
    std::lock_guard lock(mutex_);
    uint32_t index = 0;
    while (index < kMaxStreams && streams_[index].open) {
        ++index;
    }
    if (index == kMaxStreams) {
        return rex::Err<rex::apu::AudioStreamID>(rex::ErrorCategory::kRuntime,
                                                 "all audio streams are open");
    }

    Stream& stream = streams_[index];
    stream.open = true;
    stream.generation = next_generation_++;
    stream.on_frame_played = std::move(on_frame_played);

    if (owner_ == kMaxStreams && refii::vfs::SetHostAudioCreditSink(&CreditFrames, this)) {
        owner_ = index;
        refii::vfs::SetHostAudioDriverInstalled(true);
        REXLOG_INFO(
            "refii audio: render driver client {} bound to the host sink; guest output is {} Hz "
            "{} ch, {} samples per frame, handed to Godot's audio effect as submitted",
            index, refii::vfs::kGuestAudioSampleRate, refii::vfs::kGuestAudioChannels,
            refii::vfs::kGuestAudioSamplesPerFrame);
    } else {
        // Still a usable stream — it just has nowhere to play. Refusing it would fail the
        // client's registration outright, which is a worse outcome than a second client
        // running silently.
        REXLOG_WARN("refii audio: host sink already owned; client {} will run silently", index);
    }
    return static_cast<rex::apu::AudioStreamID>(index + 1);
}

void HostAudioSystem::CloseStream(rex::apu::AudioStreamID stream) {
    const uint32_t index = static_cast<uint32_t>(stream) - 1;
    if (index >= kMaxStreams) {
        return;
    }
    bool owned = false;
    {
        std::lock_guard lock(mutex_);
        streams_[index].open = false;
        streams_[index].on_frame_played = nullptr;
        owned = owner_ == index;
        if (owned) {
            owner_ = kMaxStreams;
        }
    }
    if (owned) {
        refii::vfs::SetHostAudioCreditSink(nullptr, nullptr);
        refii::vfs::SetHostAudioDriverInstalled(false);
    }
}

void HostAudioSystem::CreditFrames(void* context, uint32_t frames) {
    auto* system = static_cast<HostAudioSystem*>(context);
    if (system == nullptr) {
        return;
    }
    uint32_t index = 0;
    uint32_t generation = 0;
    {
        std::lock_guard lock(system->mutex_);
        index = system->owner_;
        if (index == kMaxStreams) {
            return;
        }
        generation = system->streams_[index].generation;
    }
    system->Credit(index, generation, frames);
}

void HostAudioSystem::Credit(uint32_t index, uint32_t generation, uint32_t frames) {
    // One credit per frame consumed, exactly as a device's playback thread gives them. This
    // is the guest's audio clock; crediting more than was taken lets the guest run ahead of
    // what is audible.
    std::lock_guard lock(mutex_);
    Stream& stream = streams_[index];
    if (!stream.open || stream.generation != generation || !stream.on_frame_played) {
        return;
    }
    for (uint32_t i = 0; i < frames; ++i) {
        stream.on_frame_played();
    }
}

rex::Result<void> HostAudioSystem::Submit(rex::apu::AudioStreamID stream,
                                          rex::apu::AudioFrame frame) {
    const uint32_t index = static_cast<uint32_t>(stream) - 1;
    uint32_t generation = 0;
    bool owns_sink = false;
    {
        std::lock_guard lock(mutex_);
        if (index >= kMaxStreams || !streams_[index].open) {
            return rex::Err(rex::ErrorCategory::kNotFound, "unknown audio stream");
        }
        generation = streams_[index].generation;
        owns_sink = owner_ == index;
    }

    if (!owns_sink) {
        // Another client holds the ring. Credit immediately so this one keeps running
        // rather than stalling behind a queue it can never drain.
        Credit(index, generation, 1);
        return rex::Ok();
    }

    // The ring carries the frame as the guest made it — planar big-endian float32, 256
    // samples per channel — and the output stage converts at pull time, because only it
    // knows whether the device is stereo or 5.1 (godot_audio_effect.cpp). The kernel has
    // already put it in host order, so it goes back here: a bit-exact round trip.
    std::array<float, rex::apu::kAudioFrameSamples> planar_be;
    for (size_t i = 0; i < planar_be.size(); ++i) {
        planar_be[i] =
            std::bit_cast<float>(__builtin_bswap32(std::bit_cast<uint32_t>(frame[i])));
    }

    // ALWAYS PUSH, even when the host is playing individual voices instead of this mix.
    //
    // There used to be a short-circuit here that credited immediately and returned when
    // per-voice playback owned the output. It looked reasonable — why queue a frame nobody
    // will play? — and it silently deleted the guest's audio clock, because
    // PushHostAudioFrame is the ONLY blocking call in this path. Credited on submit with
    // nothing to wait for, the guest's audio worker free-ran at CPU speed, produced PCM far
    // faster than real time, and overflowed every per-voice ring downstream.
    //
    // Silencing the mix is the HOST's job: it keeps consuming at 48 kHz and pushes zeros
    // instead. The clock is then identical in both modes, which is the point — Stage 2
    // should change what reaches the speakers, not how time passes.
    if (!refii::vfs::PushHostAudioFrame(planar_be.data(), kConsumerTimeoutMs)) {
        // Dropped rather than queued. Credit anyway so the guest keeps running; the ring
        // has already logged why.
        Credit(index, generation, 1);
    }

    ReportHealth();
    return rex::Ok();
}

rex::apu::AudioStats HostAudioSystem::GetStats() const {
    rex::apu::AudioStats stats;
    {
        std::lock_guard lock(mutex_);
        for (const Stream& stream : streams_) {
            stats.open_streams += stream.open ? 1u : 0u;
        }
    }
    stats.queued_frames = refii::vfs::HostAudioQueuedFrames();
    return stats;
}

void HostAudioSystem::ReportHealth() {
    // The kernel submits one frame at a time, under its own lock.
    if (++frames_submitted_ % kHealthReportFrames != 0) {
        return;
    }

    uint64_t pushed = 0;
    uint64_t popped = 0;
    uint64_t dropped = 0;
    refii::vfs::HostAudioCounters(&pushed, &popped, &dropped);

    // The submit count IS the elapsed time here — the guest only gets to submit when the
    // host consumes, so 1875 frames is 10 seconds of real playback by definition. That is
    // what makes this a useful clock check rather than just a counter dump.
    REXLOG_INFO(
        "refii audio: {} frames submitted, {} queued by host, {} played, {} dropped, "
        "{} waiting",
        frames_submitted_, pushed, popped, dropped, refii::vfs::HostAudioQueuedFrames());

    if (refii::vfs::VoiceCaptureActive()) {
        uint32_t live = 0;
        uint64_t held = 0;
        uint64_t taken = 0;
        uint64_t snapshots = 0;
        refii::vfs::VoiceCaptureStats(&live, &held, &taken, &snapshots);

        // `held` climbing while `taken` stays at zero means the host is snapshotting the
        // voices but never draining them — which is a different fault from the host not
        // seeing the voices at all, and the two are indistinguishable without both numbers.
        REXLOG_INFO(
            "refii audio: voices {} live, {} bytes held, {} bytes taken by host, "
            "{} snapshots",
            live, held, taken, snapshots);
    }
}

rex::Result<void> HostAudioModule::Connect(rex::IInterfaceFactory& factory) {
    settings_ = factory.Get<rex::ISettingsRegistry>();
    logger_ = factory.Get<rex::ILogger>();
    if (auto added = logger_->AddCategories(::rex::log::kHostAudioLog); !added) {
        return added;
    }
    if (auto registered = settings_->Register(system_.GetSettings()); !registered) {
        logger_->RemoveCategories(::rex::log::kHostAudioLog);
        return registered;
    }
    return rex::Ok();
}

void HostAudioModule::Disconnect() {
    settings_->Unregister(system_.GetSettings());
    logger_->RemoveCategories(::rex::log::kHostAudioLog);
    settings_ = nullptr;
    logger_ = nullptr;
}

}  // namespace refii::host
