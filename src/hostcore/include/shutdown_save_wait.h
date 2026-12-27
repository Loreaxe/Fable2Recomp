// refii — a quit lets a save that is being written finish.
//
// The guest is stopped at its next kernel wait (KernelState::TerminateTitle, XThread::
// CheckTitleTermination), and a save waits on every one of its writes: whatever the shutdown's own
// budget is, a save caught by it is cut short there. So the guest is only asked to stop once no save
// package is part-written. With none, which is every ordinary quit, this costs nothing.

#pragma once

#include <chrono>

namespace refii::hostcore {

/// The longest a quit waits for a save: far beyond a healthy one (well under a second), short enough
/// for a disk that hangs. A save cut off after it is put back to its last state at the next open.
constexpr std::chrono::seconds kSaveWaitBudget{10};

/// Runs `pump` until `writing` answers false or `budget` is over; true when no save is left part-written.
template <typename Writing, typename Pump>
bool WaitForSave(Writing&& writing, Pump&& pump, std::chrono::steady_clock::duration budget = kSaveWaitBudget) {
    const auto deadline = std::chrono::steady_clock::now() + budget;
    while (writing()) {
        if (std::chrono::steady_clock::now() >= deadline) {
            return false;
        }
        pump();
    }
    return true;
}

}  // namespace refii::hostcore
