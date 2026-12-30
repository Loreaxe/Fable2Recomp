// refii - whether the guest's own GPU draws in this session
//
// The hooks cut work that no GPU would see (refii_bridge_guest_gpu_present). Whether one is there is
// known only once the title has its graphics driver, and must be stated before the guest's first
// thread runs. ITitleEvents::OnTitleLaunch is the call between the two; TitleApp::OnTitleLaunch comes
// before the driver.

#pragma once

#include <cstdint>

#include <rex/gpu/graphics_system.h>
#include <rex/kernel/title_runtime.h>
#include <rex/module.h>

#include "core/rex_log.h"

extern "C" void RefiiVfsSetGuestGpuPresent(int32_t present);

namespace refii::host {

class GuestGpuModule final : public rex::Module, public rex::kernel::TitleEvents {
public:
    REX_MODULE_NAME("refii_guest_gpu")
    REX_SERVES(::rex::kernel::ITitleEvents)

    [[nodiscard]] rex::Result<void> OnTitleLaunch(rex::kernel::TitleRuntime&) override {
        const rex::gpu::IGraphicsSystem* const graphics = REX_GRAPHICS();
        const bool present = graphics != nullptr && graphics->HasDriver();
        RefiiVfsSetGuestGpuPresent(present ? 1 : 0);
        if (present) {
            REXLOG_INFO("Refii: the guest draws through the {} driver", graphics->GetDriverName());
        } else {
            REXLOG_INFO("Refii: no guest GPU, only the host draws");
        }
        return rex::Ok();
    }
};

}  // namespace refii::host
