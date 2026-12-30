// When a repeated fault is given up on (src/hostcore/include/repeated_fault.h): a declined fault on
// its third time, a watched page that is lifted and armed again never.
// Build: c++ -std=c++20 -I src/hostcore/include tools/tests/repeated_fault_test.cpp && ./a.out

#undef NDEBUG
#include <cassert>
#include <cstdio>

#include "repeated_fault.h"

using refii::hostcore::fault::RepeatedFault;

int main() {
    constexpr std::uintptr_t kPc = 0x1000, kAddress = 0x1FCA5DE14;
    {
        RepeatedFault declined;
        assert(!declined.Note(7, kPc, kAddress, 100.0));
        assert(!declined.Note(7, kPc, kAddress, 100.1));
        assert(declined.Note(7, kPc, kAddress, 100.2));
    }
    {
        RepeatedFault watched;  // one page, lifted and armed again a hundred times in a millisecond
        for (int i = 0; i < 100; ++i) {
            assert(!watched.Note(7, kPc, kAddress, 100.0 + i * 0.01));
            watched.Served(7, kAddress);
        }
        // The next one is declined: still found on its third time.
        assert(!watched.Note(7, kPc, kAddress, 101.1));
        assert(!watched.Note(7, kPc, kAddress, 101.2));
        assert(watched.Note(7, kPc, kAddress, 101.3));
    }
    {
        RepeatedFault declined;  // the runtime comes back from a declined fault as well
        for (int i = 0; i < 2; ++i) {
            assert(!declined.Note(7, kPc, kAddress, 100.0 + i * 0.1));
            declined.Declined(7, kAddress);
            declined.Served(7, kAddress);
        }
        assert(declined.Note(7, kPc, kAddress, 100.2));
    }
    {
        RepeatedFault mixed;  // declined once, resolved the next time: the count starts again
        assert(!mixed.Note(7, kPc, kAddress, 100.0));
        mixed.Declined(7, kAddress);
        mixed.Served(7, kAddress);
        assert(!mixed.Note(7, kPc, kAddress, 100.1));
        mixed.Served(7, kAddress);
        assert(!mixed.Note(7, kPc, kAddress, 100.2));
        assert(!mixed.Note(7, kPc, kAddress, 100.3));
        assert(mixed.Note(7, kPc, kAddress, 100.4));
    }
    {
        RepeatedFault other;  // another thread's or address's progress is not this fault's
        assert(!other.Note(7, kPc, kAddress, 100.0));
        other.Served(8, kAddress);
        other.Served(7, kAddress + 4);
        assert(!other.Note(7, kPc, kAddress, 100.1));
        assert(other.Note(7, kPc, kAddress, 100.2));
    }
    {
        RepeatedFault slow;  // outside the five milliseconds the count starts again
        assert(!slow.Note(7, kPc, kAddress, 100.0));
        assert(!slow.Note(7, kPc, kAddress, 100.1));
        assert(!slow.Note(7, kPc, kAddress, 106.0));
    }
    std::puts("repeated_fault_test: OK");
    return 0;
}
