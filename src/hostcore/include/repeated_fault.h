#pragma once
// When a fault that keeps coming back is one nothing will ever resolve. Pure, so
// tools/tests/repeated_fault_test.cpp runs it without a guest.

#include <cstdint>

namespace refii::hostcore::fault {

/// The same thread, pc and address three times in five milliseconds, with nothing done about it in
/// between. The runtime passes a fault that nothing claims on to the action it replaced, which says
/// so here (`Declined`). A fault the runtime comes back from without that was resolved (`Served`): a
/// page watch lifted for a write is progress, however soon a guest GPU arms the page again. One
/// tracker for every thread; the caller serialises.
struct RepeatedFault {
    long tid = 0;
    std::uintptr_t pc = 0;
    std::uintptr_t address = 0;
    int count = 0;
    bool declined = false;
    double first_ms = 0.0;

    /// Counts this fault. True when it is the third without progress.
    bool Note(long fault_tid, std::uintptr_t fault_pc, std::uintptr_t fault_address, double now_ms) {
        if (count > 0 && tid == fault_tid && pc == fault_pc && address == fault_address &&
            now_ms - first_ms < 5.0) {
            declined = false;
            return ++count >= 3;
        }
        *this = RepeatedFault{fault_tid, fault_pc, fault_address, 1, false, now_ms};
        return false;
    }

    /// Nothing claimed the fault `fault_tid` is in: the `Served` that follows does not count.
    void Declined(long fault_tid, std::uintptr_t fault_address) {
        if (tid == fault_tid && address == fault_address) {
            declined = true;
        }
    }

    /// The runtime came back from the fault `fault_tid` is in: the count starts again.
    void Served(long fault_tid, std::uintptr_t fault_address) {
        if (tid == fault_tid && address == fault_address && !declined) {
            count = 0;
        }
    }
};

}  // namespace refii::hostcore::fault
