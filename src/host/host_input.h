// refii - host-fed controller input
//
// Godot owns input, exactly as it owns the window and the world. This is the seam the
// guest reads through: Godot pushes a controller snapshot per frame, and the guest's
// XInput calls are served from it. Android retains physical phases through its sole
// guest owner until the successful non-null XInput state-copy path acknowledges them.
//
// It takes the place of the SDK's whole input module (rexhid) rather than being a driver
// inside it. That module always gives user 0 a pad, an idle one when no device is there,
// and counts packets of its own; the guest here must see exactly what Godot published —
// "not connected" included — and the packet number that goes with it.

#pragma once

#include <cstdint>
#include <memory>

#include <rex/hid/input_system.h>
#include <rex/logging/logger.h>
#include <rex/module.h>
#include <rex/settings_registry.h>

namespace refii::host {

/// One controller's state, in XInput terms, as the host last published it.
///
/// Deliberately the Xbox's own vocabulary rather than Godot's: the guest is the consumer
/// and translating once on the way in is cheaper and less lossy than translating on
/// every read. Button bits are X_INPUT_GAMEPAD_*.
struct ControllerState {
    bool connected = false;
    uint16_t buttons = 0;
    uint8_t left_trigger = 0;
    uint8_t right_trigger = 0;
    int16_t thumb_lx = 0;
    int16_t thumb_ly = 0;
    int16_t thumb_rx = 0;
    int16_t thumb_ry = 0;
};

/// Xbox 360 supports four pads and so does the guest; anything above this is refused
/// rather than silently folded onto pad 0.
inline constexpr uint32_t kMaxControllers = 4;

/// Publishes a controller snapshot. Safe to call from the host's frame thread while the
/// guest reads on its own threads.
void PublishControllerState(uint32_t user_index, const ControllerState& state);

/// Android owner publication tagged with a stable physical phase; analog changes do
/// not change this token. A zero token requests no acknowledgment.
void PublishControllerStateTracked(uint32_t user_index, const ControllerState& state, uint64_t token);

/// The last phase actually copied by a successful non-null guest state query.
uint64_t ControllerReadReceipt(uint32_t user_index);

/// The rumble the guest most recently asked for, so the host can drive it. Returns false
/// when the index is out of range.
bool TakeVibration(uint32_t user_index, uint16_t* out_left, uint16_t* out_right);

/// The guest-facing input system. Guest user N reads slot N, and reads only what
/// PublishControllerState wrote.
///
/// The keyboard, mouse and key-binding half of the interface serves the SDK's own window and
/// its overlays, which a hosted guest does not have: nothing is ever down, nothing moves and
/// there are no bindings.
class HostInputSystem final : public rex::hid::IInputSystem {
public:
    HostInputSystem();
    ~HostInputSystem() override;

    rex::hid::InputSettings& GetSettings() override { return settings_; }

    [[nodiscard]] rex::Result<PadReading> GetState(uint32_t user) override;
    /// Confirms this exact thread's coherent state snapshot after XAM copied it into the
    /// guest's buffer, excluding queries without one.
    void OnStateDelivered(uint32_t user, const PadReading& reading) override;
    [[nodiscard]] rex::Result<uint16_t> TakePadPresses(uint32_t user) override;
    [[nodiscard]] rex::Result<rex::hid::PadCapabilities> GetCapabilities(uint32_t user) override;
    [[nodiscard]] rex::Result<void> SetVibration(uint32_t user,
                                                 const rex::hid::PadVibration& motors) override;
    [[nodiscard]] rex::Result<rex::hid::PadKeystroke> GetKeystroke(
        uint32_t user, rex::hid::KeystrokeSource sources) override;
    [[nodiscard]] rex::Result<rex::hid::PadInfo> GetPadInfo(uint32_t user) override;
    [[nodiscard]] rex::ScopeGuard OnConnectionChange(
        rex::MoveOnlyFunction<void(uint32_t user, bool connected)> fn) override;

    /// The host decides what reaches the guest, and publishes a neutral pad when nothing should.
    void AcquireUIBlock() override {}
    void ReleaseUIBlock() override {}

    bool IsKeyDown(rex::VirtualKey) const override { return false; }
    bool IsAnyKeyDown() const override { return false; }
    rex::KeyModifiers GetModifiers() const override { return {}; }
    rex::PointerState GetPointer() const override { return {}; }
    bool IsButtonDown(rex::MouseButton) const override { return false; }
    bool IsAnyButtonDown() const override { return false; }
    bool TakePointerMoved() override { return false; }
    rex::PointerDelta TakeMotion() override { return {}; }
    rex::PointerDelta PeekMotion() const override { return {}; }
    int32_t TakeWheel() override { return 0; }
    int32_t GetWheel() const override { return 0; }
    void SetPointerMode(rex::PointerMode) override {}
    void OnInputEvent(rex::InputEvent&) override {}
    void SetInputCaptured(bool) override {}
    rex::PointerMode GetPointerModeToApply() const override { return rex::PointerMode::kFree; }
    [[nodiscard]] rex::ScopeGuard SetPointerModeListener(rex::MoveOnlyFunction<void()>) override {
        return {};
    }
    rex::hid::IBindingSet& GetKeyBindings() override;
    [[nodiscard]] std::unique_ptr<rex::hid::IBindingSet> CreateBindingSet(
        std::span<const rex::hid::BindingConfig> configs, std::string_view scope) override;
    [[nodiscard]] std::unique_ptr<rex::hid::IKeyCapture> CreateKeyCapture(
        rex::hid::KeyCaptureConfig config) override;
    [[nodiscard]] rex::Result<rex::KeyChord> ParseKeyChord(std::string_view text) const override;
    [[nodiscard]] std::string FormatKeyChord(rex::KeyChord chord) const override;
    [[nodiscard]] rex::VirtualKey ParseVirtualKey(std::string_view name) const override;
    [[nodiscard]] std::string VirtualKeyToString(rex::VirtualKey key) const override;
    [[nodiscard]] rex::Result<rex::InputSource> ParseInputSource(
        std::string_view text) const override;
    [[nodiscard]] std::string InputSourceToString(const rex::InputSource& source) const override;

private:
    rex::hid::InputSettings settings_;
    std::unique_ptr<rex::hid::IBindingSet> no_bindings_;
};

/// Serves HostInputSystem in place of the SDK's input module.
class HostInputModule final : public rex::Module {
public:
    REX_MODULE_NAME("refii_host_input")
    REX_SERVES_FROM(system_, ::rex::hid::IInputSystem)
    REX_NEEDS(::rex::ISettingsRegistry, ::rex::ILogger)

    [[nodiscard]] rex::Result<void> Connect(rex::IInterfaceFactory& factory) override;
    void Disconnect() override;

private:
    HostInputSystem system_;
    rex::ISettingsRegistry* settings_ = nullptr;
    rex::ILogger* logger_ = nullptr;
};

}  // namespace refii::host
