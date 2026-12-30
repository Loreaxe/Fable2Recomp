#pragma once

// refii — a guest address to its host address, the one way for hooks, host bridges and mods.
//
// `base + address` alone is wrong from 0xE0000000 up in a build whose SDK adds the physical offset
// in code (REX_PHYSICAL_OFFSET_IN_CODE: ARM64 Linux and Android, macOS on arm64). Elsewhere these
// compile to that plain addition. tools/check_guest_addresses.py refuses the plain addition.

#include <cstdint>

#include <rex/memory/mapped_ptr.h>

namespace refii {

inline uint8_t* GuestAt(uint8_t* base, uint32_t address) {
  return rex::memory::GuestPtr<uint8_t*>(base, address);
}

inline const uint8_t* GuestAt(const uint8_t* base, uint32_t address) {
  return rex::memory::GuestPtr<const uint8_t*>(const_cast<uint8_t*>(base), address);
}

inline uint8_t& GuestByte(uint8_t* base, uint32_t address) { return *GuestAt(base, address); }

inline const uint8_t& GuestByte(const uint8_t* base, uint32_t address) { return *GuestAt(base, address); }

}  // namespace refii
