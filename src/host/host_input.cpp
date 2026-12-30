#include "host_input.h"

#include <array>
#include <atomic>
#include <mutex>
#include <optional>
#include <utility>

#include <rex/logging/log_category.h>

/// The input module's log category: the kernel's input code logs under it and expects the input
/// module to have added it.
REXLOG_TABLE(kHostInputLog, hid)

namespace refii::host {

namespace {

/// One published snapshot plus its packet counter and consumption receipt tag.
///
/// Mutex-protected snapshots keep ControllerState and receipt_token coherent across threads
/// under the C++ memory model on all platforms without racing reads or torn copies.
struct Slot {
    ControllerState state{};

    /// Bumped whenever the state actually changes, so the guest can tell a fresh poll
    /// from a repeat. The guest uses packet_number for exactly this.
    std::atomic<uint32_t> packet{0};

    std::atomic<uint32_t> vibration{0};  // left << 16 | right
    uint64_t receipt_token = 0;
    std::atomic<uint64_t> consumed_token{0};
    uint16_t pending_press_mask = 0;
    uint16_t last_delivered_buttons = 0;
    std::mutex snapshot_mutex;
};

/// What one GetState on this thread returned, until XAM says it reached the guest's buffer. Per
/// thread, so a concurrent query without a buffer cannot overwrite the record another is about to
/// acknowledge.
struct ReadSnapshot {
    const HostInputSystem* system = nullptr;
    uint64_t token = 0;
    /// The presses that were over before this read and rode along on it.
    uint16_t late_presses = 0;
    rex::hid::IInputSystem::PadReading reading{};
};
thread_local std::array<ReadSnapshot, kMaxControllers> read_snapshots{};

bool SameReading(const rex::hid::IInputSystem::PadReading& a,
                 const rex::hid::IInputSystem::PadReading& b) {
    return a.packet == b.packet && a.state.buttons == b.state.buttons &&
           a.state.left_trigger == b.state.left_trigger &&
           a.state.right_trigger == b.state.right_trigger &&
           a.state.thumb_lx == b.state.thumb_lx && a.state.thumb_ly == b.state.thumb_ly &&
           a.state.thumb_rx == b.state.thumb_rx && a.state.thumb_ry == b.state.thumb_ry;
}

Slot& SlotFor(uint32_t user_index) {
    static Slot slots[kMaxControllers];
    return slots[user_index];
}

bool SameInputs(const ControllerState& a, const ControllerState& b) {
    return a.connected == b.connected && a.buttons == b.buttons &&
           a.left_trigger == b.left_trigger && a.right_trigger == b.right_trigger &&
           a.thumb_lx == b.thumb_lx && a.thumb_ly == b.thumb_ly &&
           a.thumb_rx == b.thumb_rx && a.thumb_ry == b.thumb_ry;
}

ControllerState Read(uint32_t user_index, uint32_t* out_packet, uint64_t* out_token = nullptr) {
    Slot& slot = SlotFor(user_index);
    std::lock_guard<std::mutex> lock(slot.snapshot_mutex);
    if (out_packet) *out_packet = slot.packet.load(std::memory_order_relaxed);
    if (out_token) *out_token = slot.receipt_token;
    return slot.state;
}

/// The state with the presses the guest has not seen yet added to it. They stay pending until the
/// reading reaches the guest (OnStateDelivered): XAM also asks for the state only to learn whether a
/// pad is there, and a press shorter than a poll must not go to that question.
ControllerState ReadWithPending(uint32_t user_index, uint32_t* out_packet, uint64_t* out_token,
                                uint16_t* out_late_presses) {
    Slot& slot = SlotFor(user_index);
    std::lock_guard<std::mutex> lock(slot.snapshot_mutex);
    ControllerState s = slot.state;
    if (s.connected) {
        const uint16_t delivered = static_cast<uint16_t>(s.buttons | slot.pending_press_mask);
        if (delivered != slot.last_delivered_buttons) {
            slot.packet.fetch_add(1, std::memory_order_relaxed);
            slot.last_delivered_buttons = delivered;
        }
        s.buttons = delivered;
        *out_late_presses = slot.pending_press_mask;
    }
    *out_packet = slot.packet.load(std::memory_order_relaxed);
    *out_token = slot.receipt_token;
    return s;
}

/// The answer for a slot the host has no pad in; XAM turns it into "device not connected".
rex::Error NotConnected() {
    return rex::Error(rex::ErrorCategory::kNotFound, "the host has no pad in this slot");
}

/// The bindings of a guest with no keyboard: none.
class NoBindings final : public rex::hid::IBindingSet {
public:
    [[nodiscard]] rex::Result<void> Register(rex::ISettingsRegistry&) override { return rex::Ok(); }
    void Unregister() override {}
    [[nodiscard]] size_t GetCount() const override { return 0; }
    [[nodiscard]] std::vector<rex::InputSource> GetSources(size_t) const override { return {}; }
    bool SetSource(size_t, size_t, const rex::InputSource&) override { return false; }
    bool SetSources(size_t, std::span<const rex::InputSource>) override { return false; }
    bool Clear(size_t) override { return false; }
    bool Reset(size_t) override { return false; }
    bool ResetGroup(uint32_t) override { return false; }
    [[nodiscard]] std::vector<size_t> FindConflicts(size_t, const rex::InputSource&) const override {
        return {};
    }
    [[nodiscard]] std::optional<size_t> FindBySetting(std::string_view) const override {
        return std::nullopt;
    }
    [[nodiscard]] uint32_t GetGeneration() const override { return 1; }
    [[nodiscard]] std::vector<std::string> TakeParseErrors() override { return {}; }
};

/// A capture on a guest with no keyboard: nothing is ever pressed.
class NoCapture final : public rex::hid::IKeyCapture {
public:
    void SetPadButtons(rex::EnumSet<rex::PadInput>) override {}
    void Begin() override {}
    [[nodiscard]] std::optional<rex::InputSource> Poll(
        std::chrono::steady_clock::time_point) override {
        return std::nullopt;
    }
    [[nodiscard]] bool IsPending() const override { return false; }
    [[nodiscard]] bool WasCanceled() const override { return false; }
};

}  // namespace

void PublishControllerState(uint32_t user_index, const ControllerState& state) {
    PublishControllerStateTracked(user_index, state, 0);
}

void PublishControllerStateTracked(uint32_t user_index, const ControllerState& state, uint64_t token) {
    if (user_index >= kMaxControllers) {
        return;
    }

    Slot& slot = SlotFor(user_index);
    std::lock_guard<std::mutex> lock(slot.snapshot_mutex);
    const bool changed = !SameInputs(slot.state, state);
    if (state.connected) {
        const uint16_t rising = static_cast<uint16_t>(state.buttons & ~slot.state.buttons);
        slot.pending_press_mask = static_cast<uint16_t>(slot.pending_press_mask | rising);
    } else {
        slot.pending_press_mask = 0;
        slot.last_delivered_buttons = 0;
    }
    slot.state = state;
    slot.receipt_token = token;
    if (changed) slot.packet.fetch_add(1, std::memory_order_relaxed);
}

uint64_t ControllerReadReceipt(uint32_t user_index) {
    return user_index < kMaxControllers
        ? SlotFor(user_index).consumed_token.load(std::memory_order_acquire) : 0;
}

bool TakeVibration(uint32_t user_index, uint16_t* out_left, uint16_t* out_right) {
    if (user_index >= kMaxControllers) {
        return false;
    }

    const uint32_t packed = SlotFor(user_index).vibration.load(std::memory_order_relaxed);
    if (out_left != nullptr) {
        *out_left = static_cast<uint16_t>(packed >> 16);
    }
    if (out_right != nullptr) {
        *out_right = static_cast<uint16_t>(packed & 0xFFFFu);
    }
    return true;
}

HostInputSystem::HostInputSystem() : no_bindings_(std::make_unique<NoBindings>()) {}

HostInputSystem::~HostInputSystem() = default;

rex::Result<HostInputSystem::PadReading> HostInputSystem::GetState(uint32_t user) {
    if (user >= kMaxControllers) {
        return std::unexpected(NotConnected());
    }
    ReadSnapshot& captured = read_snapshots[user];
    captured = {};
    uint32_t packet = 0;
    uint64_t token = 0;
    uint16_t late_presses = 0;
    const ControllerState state = ReadWithPending(user, &packet, &token, &late_presses);
    if (!state.connected) {
        return std::unexpected(NotConnected());
    }

    PadReading reading;
    reading.packet = packet;
    reading.state.buttons = state.buttons;
    reading.state.left_trigger = state.left_trigger;
    reading.state.right_trigger = state.right_trigger;
    reading.state.thumb_lx = state.thumb_lx;
    reading.state.thumb_ly = state.thumb_ly;
    reading.state.thumb_rx = state.thumb_rx;
    reading.state.thumb_ry = state.thumb_ry;
    captured.system = this;
    captured.token = token;
    captured.late_presses = late_presses;
    captured.reading = reading;
    return reading;
}

void HostInputSystem::OnStateDelivered(uint32_t user, const PadReading& reading) {
    if (user >= kMaxControllers) {
        return;
    }
    ReadSnapshot& captured = read_snapshots[user];
    if (captured.system != this || !SameReading(captured.reading, reading)) {
        return;
    }
    Slot& slot = SlotFor(user);
    if (captured.late_presses != 0) {
        std::lock_guard<std::mutex> lock(slot.snapshot_mutex);
        slot.pending_press_mask =
            static_cast<uint16_t>(slot.pending_press_mask & ~captured.late_presses);
    }
    if (captured.token != 0) {
        uint64_t before = slot.consumed_token.load(std::memory_order_relaxed);
        // Contention fails closed; another actual state copy can retry this same phase.
        for (int attempt = 0; attempt < 8 && before < captured.token; ++attempt) {
            if (slot.consumed_token.compare_exchange_strong(before, captured.token,
                                                            std::memory_order_release,
                                                            std::memory_order_relaxed)) {
                break;
            }
        }
    }
    captured = {};
}

rex::Result<uint16_t> HostInputSystem::TakePadPresses(uint32_t user) {
    // Only the SDK's own dialogs take presses here, and those need a window. The guest's go
    // through GetState, where a press between two reads is kept.
    if (user >= kMaxControllers || !Read(user, nullptr).connected) {
        return std::unexpected(NotConnected());
    }
    return uint16_t{0};
}

rex::Result<rex::hid::PadCapabilities> HostInputSystem::GetCapabilities(uint32_t user) {
    if (user >= kMaxControllers || !Read(user, nullptr).connected) {
        return std::unexpected(NotConnected());
    }

    // A plain wired gamepad. The capability gamepad/vibration fields are MASKS of what
    // the device can report, not a reading — every bit set means "this pad has all the
    // usual controls", which is what a host feeding a virtual pad should claim.
    rex::hid::PadCapabilities caps;
    caps.subtype = 0x01;  // XINPUT_DEVSUBTYPE_GAMEPAD
    caps.flags = 0;
    caps.supported.buttons = 0xFFFF;
    caps.supported.left_trigger = 0xFF;
    caps.supported.right_trigger = 0xFF;
    caps.supported.thumb_lx = static_cast<int16_t>(0xFFFFu);
    caps.supported.thumb_ly = static_cast<int16_t>(0xFFFFu);
    caps.supported.thumb_rx = static_cast<int16_t>(0xFFFFu);
    caps.supported.thumb_ry = static_cast<int16_t>(0xFFFFu);
    caps.motors.left_motor = 0xFFFF;
    caps.motors.right_motor = 0xFFFF;
    return caps;
}

rex::Result<void> HostInputSystem::SetVibration(uint32_t user,
                                                const rex::hid::PadVibration& motors) {
    if (user >= kMaxControllers || !Read(user, nullptr).connected) {
        return std::unexpected(NotConnected());
    }

    // Stored rather than applied: the host owns the actual device, so rumble is its to
    // deliver. Kept even if nothing reads it yet, because dropping it silently would
    // make a later "why is there no rumble" hunt start in the wrong place.
    const uint32_t packed = (static_cast<uint32_t>(motors.left_motor) << 16) |
                            static_cast<uint32_t>(motors.right_motor);
    SlotFor(user).vibration.store(packed, std::memory_order_relaxed);
    return rex::Ok();
}

rex::Result<rex::hid::PadKeystroke> HostInputSystem::GetKeystroke(uint32_t,
                                                                  rex::hid::KeystrokeSource) {
    // No keystroke translation. This is the pad-to-virtual-key path the dashboard and
    // text entry use; the guest polls the state for gameplay. "Nothing queued" is true
    // and is what the title expects when idle.
    return std::unexpected(rex::Error(rex::ErrorCategory::kNotFound, "no keystroke is waiting"));
}

rex::Result<rex::hid::PadInfo> HostInputSystem::GetPadInfo(uint32_t user) {
    if (user >= kMaxControllers || !Read(user, nullptr).connected) {
        return std::unexpected(NotConnected());
    }
    return rex::hid::PadInfo{.type = rex::hid::PadType::kX360};
}

rex::ScopeGuard HostInputSystem::OnConnectionChange(rex::MoveOnlyFunction<void(uint32_t, bool)>) {
    // Never called. The guest has always had four slots that do not come and go, some of them
    // answering "not connected", and learns of a pad by polling; it was never sent the console's
    // "input devices changed" notification.
    return {};
}

rex::hid::IBindingSet& HostInputSystem::GetKeyBindings() { return *no_bindings_; }

std::unique_ptr<rex::hid::IBindingSet> HostInputSystem::CreateBindingSet(
    std::span<const rex::hid::BindingConfig>, std::string_view) {
    return std::make_unique<NoBindings>();
}

std::unique_ptr<rex::hid::IKeyCapture> HostInputSystem::CreateKeyCapture(
    rex::hid::KeyCaptureConfig) {
    return std::make_unique<NoCapture>();
}

rex::Result<rex::KeyChord> HostInputSystem::ParseKeyChord(std::string_view text) const {
    return rex::ParseKeyChord(text);
}

std::string HostInputSystem::FormatKeyChord(rex::KeyChord chord) const {
    return rex::KeyChordToString(chord);
}

rex::VirtualKey HostInputSystem::ParseVirtualKey(std::string_view name) const {
    return rex::ParseVirtualKey(name);
}

std::string HostInputSystem::VirtualKeyToString(rex::VirtualKey key) const {
    return rex::VirtualKeyToString(key);
}

rex::Result<rex::InputSource> HostInputSystem::ParseInputSource(std::string_view text) const {
    return rex::ParseInputSource(text);
}

std::string HostInputSystem::InputSourceToString(const rex::InputSource& source) const {
    return rex::InputSourceToString(source);
}

rex::Result<void> HostInputModule::Connect(rex::IInterfaceFactory& factory) {
    settings_ = factory.Get<rex::ISettingsRegistry>();
    logger_ = factory.Get<rex::ILogger>();
    if (auto added = logger_->AddCategories(::rex::log::kHostInputLog); !added) {
        return added;
    }
    if (auto registered = settings_->Register(system_.GetSettings()); !registered) {
        logger_->RemoveCategories(::rex::log::kHostInputLog);
        return registered;
    }
    // The app loads a driver module for every name in hid.drivers. The pads are the host's.
    if (auto none = system_.GetSettings().drivers.SetText(rex::SettingLayer::kLock, ""); !none) {
        Disconnect();
        return none;
    }
    return rex::Ok();
}

void HostInputModule::Disconnect() {
    settings_->Unregister(system_.GetSettings());
    logger_->RemoveCategories(::rex::log::kHostInputLog);
    settings_ = nullptr;
    logger_ = nullptr;
}

}  // namespace refii::host
