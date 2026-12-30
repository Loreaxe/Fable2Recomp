// refii — the payload/host C ABI for the ReXGlue runtime entries the payload calls.
//
// Same contract as core/payload_bridge.h: C linkage, explicit-width scalars, nothing owned
// crossing. No rex object crosses either: what the payload needs of one is an entry here.

#pragma once

#include <stddef.h>
#include <stdint.h>

extern "C" {

uint64_t refii_bridge_rex_query_guest_tick_count(void);

/// The guest's time base, owned by the host.
///
/// The in-game loop runs its own wall-clock accumulator on `mftb` and discards the backlog when
/// it falls behind (0x82276FA4) rather than catching up.
///
/// Modes: 0 off (real clock), 1 paced (cap the advance between reads on a thread), 2 driven
/// (time advances only when the host grants steps, so the guest's rate is Godot's and its
/// stepping is deterministic, as lockstep multiplayer requires).
void refii_bridge_rex_set_time_base_mode(int mode);
int refii_bridge_rex_time_base_mode(void);

/// Grants the guest `steps` high-frequency steps of time. Driven mode only.
void refii_bridge_rex_advance_time_base(uint32_t steps);

/// Signals that the guest's 30 Hz high-frequency step completed, allowing the next queued
/// driven-mode step to advance the virtual clock without triggering a multi-step re-base drop.
void refii_bridge_rex_note_guest_step(void);

/// Freezes or unfreezes the driven time base for an intentional host hold (pause, load cover)
/// so the grant-silence watchdog does not resume real-rate guest stepping.
void refii_bridge_rex_set_time_base_frozen(int frozen);

/// Driven mode, this thread only: while on, clock reads answer the virtual tick plus the real
/// time since the slice began, so a guest loop bounded by "now + N ms" runs N real
/// milliseconds instead of until the next grant. Off restores the frozen tick.
void refii_bridge_rex_time_base_real_slice(int on);

/// `capped` reads held back in paced mode, `granted` steps handed over in driven mode, and
/// `watchdog` lapses where no grant arrived and time resumed on its own (the host is not
/// stepping). The high 32 bits of each carry, respectively: dropped grants, the permille of
/// clock reads that took the lock, and the pending-step backlog.
void refii_bridge_rex_time_base_stats(uint64_t* out_capped, uint64_t* out_granted,
                                      uint64_t* out_watchdog);
void* refii_bridge_rex_resolve_indirect_function(uint32_t guest_address);
/// Whether a guest address is a known function (the dispatcher's own table). The resolver above
/// never fails: an unknown address resolves to a trap that ends the process.
int32_t refii_bridge_rex_has_function(uint32_t guest_address);

/// Gives `host_function` (a PPCFunc: void(PPCContext&, uint8_t*)) a GUEST address the guest can
/// call through its function table — what a Lua C function registered into the game VM needs.
/// 0 when there is no title or its thunk pool is exhausted.
uint32_t refii_bridge_rex_allocate_thunk(void* host_function);
/// The title's game folder (`title.game_root`) as a UTF-8 path written into `out` (NUL-terminated when capacity > 0).
/// Returns the required length (excluding NUL), or 0 when unavailable.
size_t refii_bridge_rex_game_data_root(char* out, size_t capacity);

/// The title's update folder (`title.update_root`) as a UTF-8 path written into `out` (NUL-terminated when capacity > 0).
/// Returns the required length (excluding NUL), or 0 when unavailable.
size_t refii_bridge_rex_update_data_root(char* out, size_t capacity);

/// Returns 1 if the guest heap covering [address, address + round_up(size, page_size)) exists,
/// has matching page size, and is completely unallocated/free; otherwise 0.
int32_t refii_bridge_rex_is_heap_range_free(uint32_t address, uint32_t size, uint32_t page_size);

/// Releases a reservation at `address` on its owning guest heap, if kernel memory and heap exist.
void refii_bridge_rex_heap_release(uint32_t address);

/// Guest virtual memory base pointer, or nullptr with no title loaded.
uint8_t* refii_bridge_rex_virtual_membase(void);

// THE PPC HELPERS THE GENERATED CODE CALLS, for a payload built by another C++ compiler than the
// SDK's libraries (Windows: ours are MSVC's, the player's is MinGW). rex_bridge_payload.cpp defines
// each rex::ppc name over these there.

/// Logs a guest trap instruction. `context` is the caller's PPCContext.
void refii_bridge_rex_ppc_trap(void* context, uint8_t* base, uint16_t trap_type);
/// The calling thread's host jump buffer (a std::jmp_buf) for a guest jump buffer address.
void* refii_bridge_rex_ppc_jump_buffer(uint32_t guest_address);
/// Ends the guest thread for an instruction the generator does not translate. Does not return.
void refii_bridge_rex_ppc_unimplemented(const char* opcode);
uint32_t refii_bridge_rex_mmio_load32(uint32_t address);
void refii_bridge_rex_mmio_store32(uint32_t address, uint32_t value);
/// Ends the process, naming a store narrower than a register. Does not return.
void refii_bridge_rex_mmio_narrow_store(uint32_t address, uint32_t size);
/// The bytes of section `name` of the loaded image at `image`, their count in `size`; null when it
/// has none.
const uint8_t* refii_bridge_rex_find_image_section(const void* image, const char* name,
                                                   size_t* size);

/// The calling guest thread's KTHREAD address, or 0 outside a guest thread.
uint32_t refii_bridge_rex_xthread_guest_object(void);

// THE SETTINGS A PAYLOAD READS (src/core/payload_settings.cpp). The payload owns none itself: the
// registry is the SDK's C++ and stays on the host's side.

/// `language.over_profile`: start in the console's language even when the profile stores another.
int32_t refii_bridge_setting_language_over_profile(void);
/// `lua.trace_script_loads`: log script source paths at the Lua file-load choke point.
int32_t refii_bridge_setting_lua_trace_script_loads(void);

}  // extern "C"
