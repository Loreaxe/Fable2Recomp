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
#include <rex/settings_registry.h>

#include "core/locked_settings.h"
#include "core/rex_log.h"

extern "C" void RefiiVfsSetGuestGpuPresent(int32_t present);
extern "C" void RefiiVfsSetGuestGpuRefused(int32_t refused);

namespace refii::host {

class GuestGpuModule final : public rex::Module, public rex::kernel::TitleEvents {
public:
    REX_MODULE_NAME("refii_guest_gpu")
    REX_SERVES(::rex::kernel::ITitleEvents)

    [[nodiscard]] rex::Result<void> OnTitleLaunch(rex::kernel::TitleRuntime&) override {
        const rex::gpu::IGraphicsSystem* const graphics = REX_GRAPHICS();
        const bool present = graphics != nullptr && graphics->HasDriver();
        if (present) {
            if (auto kept = refii::settings::KeepReadbackOn(REX_SETTINGS()); !kept) {
                return kept;
            }
        }
        // A driver that is loaded and did not take the title found nothing it can use.
        const bool refused = !present && refii::settings::IsXenosDriverLoaded(REX_SETTINGS());
        RefiiVfsSetGuestGpuRefused(refused ? 1 : 0);
        RefiiVfsSetGuestGpuPresent(present ? 1 : 0);
        if (present) {
            REXLOG_INFO("Refii: the guest draws through the {} driver", graphics->GetDriverName());
        } else {
            REXLOG_INFO("Refii: no guest GPU, only the host draws{}",
                        refused ? "; the driver cannot use this graphics card" : "");
        }
        return rex::Ok();
    }
};

}  // namespace refii::host
