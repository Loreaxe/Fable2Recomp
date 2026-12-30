// refii - the loader check: how a title's own loader reads its resources, counted, and compared with
// what Godot's mount would have given. A test tool, off unless REFII_LOADER_CHECK says "count" or
// "compare". It serves nothing: the guest reads and uses its own bytes in every mode.
//
// "count" keeps numbers only. "compare" also copies the bytes of every finished read and lets a thread
// of its own ask Godot for the same range and compare. The log gets a line of numbers when they have
// changed, at most every ten seconds, and the first differences.
//
// A C ABI, as the payload may import no C++ symbol (core/payload_bridge.h). The rules are in
// core/loader_check_core.h.

#pragma once

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define REFII_LOADER_CHECK_OFF 0
#define REFII_LOADER_CHECK_COUNT 1
#define REFII_LOADER_CHECK_COMPARE 2

/// The mode, read from the environment once. A hook that gets OFF does nothing further.
int32_t refii_loader_check_mode(void);

/// The guest opened `size` bytes at `offset` of the resource `hash` and got `request`. A size of
/// 0xFFFFFFFF is "to the end". `queued`: the open handed a request to the guest's queue.
void refii_loader_check_opened(uint32_t request, uint32_t hash, uint32_t offset, uint32_t size,
                               uint32_t caller, int32_t queued);

/// A new request at this address, whoever made it: what was known about the address is void.
void refii_loader_check_created(uint32_t request);

/// The guest's queue got a request; `by_hash`: from inside an open by hash.
void refii_loader_check_submitted(int32_t by_hash);

/// A thread stood `nanoseconds` in the wait for `request`.
void refii_loader_check_waited(uint32_t request, uint64_t nanoseconds);

/// Whether the bytes of `request` are still to be compared.
int32_t refii_loader_check_wants_bytes(uint32_t request);

/// The finished bytes of `request`, copied before this returns.
void refii_loader_check_bytes(uint32_t request, const void* bytes, uint32_t size);

#ifdef __cplusplus
}
#endif
