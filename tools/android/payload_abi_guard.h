#pragma once

// Forced into every unit of the Android payload: the generated code, the hooks and the payload's own
// sources. The payload's logging crosses to the host as C (core/rex_payload_bridge.h and the log
// bridge), and a unit compiled without that setting would import the SDK's C++ logger instead.
#ifndef REFII_PAYLOAD_LOG_BRIDGE
#error "The Android payload requires the shared-runtime bridge"
#endif
