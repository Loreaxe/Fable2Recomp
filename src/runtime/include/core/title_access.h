// The running title as the host libraries reach it. Host only: the payload asks through
// core/rex_payload_bridge.h.
#pragma once

#include <rex/kernel/heap.h>
#include <rex/kernel/title_runtime.h>

namespace refii {

/// The loaded title, or nullptr before Load and after Unload.
inline rex::kernel::TitleRuntime* LoadedTitle() { return REX_RUNTIME(); }

/// The guest's address space, or nullptr with no title loaded. The SDK hands it out as the
/// ISystemHeap it implements; the heap queries we need are on the class itself.
inline rex::kernel::GuestAddressSpace* GuestSpace() {
  rex::kernel::TitleRuntime* const title = LoadedTitle();
  return title != nullptr
             ? static_cast<rex::kernel::GuestAddressSpace*>(&title->GetGuestHeap())
             : nullptr;
}

}  // namespace refii
