#pragma once
// The resolves the guest's CPU is about to read.
//
// A resolve writes the host's copy of guest memory, and copying it back to the CPU's stalls the
// GPU, so `readback_resolve` is off by default. A title that knows it reads one resolve states its
// physical address before the resolve is issued, and the backend copies that one back, whole and in
// order, before the fence behind it is answered.

#include <cstdint>

namespace rex::memory {

/// Any guest thread: the next resolve that writes `physical_address` will be read by the CPU.
void StateCpuReadResolve(uint32_t physical_address);

/// GPU command thread: true when a resolve to [address, address + length) was stated; takes it.
bool TakeCpuReadResolve(uint32_t address, uint32_t length);

}  // namespace rex::memory
