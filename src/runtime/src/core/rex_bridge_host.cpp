// refii — the host side of the payload's ReXGlue runtime bridge.
//
// Each entry is the real rex:: call, reached through C so the payload never imports a C++
// symbol from us. Lives in refii_runtime, which the payload already links, so no shadow SDK
// source is needed; the pointers are the host's own objects handed back opaquely.

#include "core/rex_payload_bridge.h"
#include "core/payload_bridge.h"

#include "core/guest_step_sampler.h"
#include "core/traced_mutex.h"

#include <algorithm>
#include <atomic>
#include <cstdlib>
#include <cstring>
#include <mutex>
#include <filesystem>
#include <string>
#include <string_view>
#include <utility>

#include "core/rex_log.h"
#include "core/title_access.h"

#include <rex/chrono.h>
#include <rex/kernel/object/kernel_thread.h>
#include <rex/kernel/title_paths.h>
#include <rex/platform/dynlib.h>
#include <rex/ppc/context.h>
#include <rex/ppc/mmio.h>
#include <rex/ppc/recompiled_code.h>

namespace {

/// The guest's time base, owned by the host.
///
/// `mftb` in recompiled code funnels through here, and the guest's in-game loop (`sub_82276D10`)
/// runs its own wall-clock accumulator on it, on its own thread, ungated by Godot. When more
/// than one step is owed it advances ONE step and re-bases the sim clock to now, discarding the
/// backlog:
///
///     82276fa4  cmpwi cr6, r30, 1
///     82276fb0  ble   cr6, loc_82276FC8   ; owed <= 1 -> normal
///     82276fb4  addi  r29, r28, 1         ; advance exactly one step
///     82276fb8  fmadd f0, f27, f24, f31   ; f24 = 0.0, so f0 = now
///     82276fbc  stfd  f0, 0x110(r31)      ; sim clock := now, backlog discarded
///
/// Modes:
///   Off     — the real host clock; the guest drops time under contention.
///   Paced   — caps the advance between consecutive reads on a thread, so the loop always finds
///             one step owed; a starved guest runs slow instead of skipping.
///   Driven  — the clock advances only when the host grants a step, so the guest's rate is
///             Godot's and its stepping is deterministic (required for lockstep multiplayer).
///
/// Other guest threads (audio, streaming, network, timed waits) read the same clock, so in
/// driven mode a watchdog resumes real-rate time after `kGrantWatchdogSteps` without a grant
/// and counts the lapse. The clock never leads real time by more than `kMaxLeadSteps`.
enum class TimeBaseMode : int { Off = 0, Paced = 1, Driven = 2 };

/// Driven by default. `{"op":"render","timeBase":0}` restores the real clock.
std::atomic<int> g_time_base_mode{static_cast<int>(TimeBaseMode::Driven)};
std::atomic<uint64_t> g_virtual_ticks{0};
std::atomic<uint64_t> g_capped_reads{0};
std::atomic<uint64_t> g_granted_steps{0};
std::atomic<uint64_t> g_watchdog_lapses{0};

/// Whether the clock is currently running on the watchdog rather than on grants.
/// `g_watchdog_lapses` counts transitions into a lapse, not reads during one.
bool g_in_lapse = false;

/// Granted steps not yet released to the guest, because releasing them would have run the
/// clock further ahead of real time than `kMaxLeadSteps` allows. Deferred, not dropped, so the
/// guest's rate equals the grant rate.
std::atomic<uint64_t> g_pending_steps{0};

/// Granted steps dropped because the backlog exceeded `kMaxPendingSteps`: the guest cannot
/// consume the rate it is granted.
std::atomic<uint64_t> g_dropped_steps{0};
refii::TracedMutex g_time_mutex{"guest clock grant"};

/// Atomic because the fast read path in `refii_bridge_rex_query_guest_tick_count` does not
/// take the lock; both are only written under `g_time_mutex`.
std::atomic<uint64_t> g_last_grant_real{0};
std::atomic<uint64_t> g_last_seen_real{0};
std::atomic<bool> g_time_base_frozen{false};
std::atomic<uint64_t> g_frozen_real_ticks{0};
std::atomic<uint64_t> g_freeze_start_real{0};
std::atomic<bool> g_step_in_flight{false};
std::atomic<uint64_t> g_step_release_real{0};
std::atomic<uint64_t> g_last_hf_step_real{0};
std::atomic<bool> g_host_read_active{false};
std::atomic<uint64_t> g_host_read_start_real{0};

/// Real clock ticks excluding intentional host freeze intervals (pause, load cover), so
/// `g_virtual_ticks` and `effective_real` stay on the same continuous timeline across holds.
uint64_t EffectiveReal(uint64_t real) {
  uint64_t frozen = g_frozen_real_ticks.load(std::memory_order_relaxed);
  if (g_time_base_frozen.load(std::memory_order_relaxed)) {
    const uint64_t start = g_freeze_start_real.load(std::memory_order_relaxed);
    if (start != 0u && real > start) {
      frozen += (real - start);
    }
  }
  return real > frozen ? (real - frozen) : 0u;
}

/// Clock reads that answered without taking the lock, and those that had to. Every guest
/// `mftb` lands here and the guest loop spins on it (`SwitchToThread` then re-read at
/// `0x82277344`), while Godot's frame takes `g_time_mutex` to grant time, so the common case
/// must stay lock-free; `g_locked_reads` shows whether it does.
std::atomic<uint64_t> g_fast_reads{0};
std::atomic<uint64_t> g_locked_reads{0};
std::atomic<bool> g_trace_clock_reads{false};

bool TraceClockReadsEnabled() {
  static const bool enabled = [] {
    const char* value = std::getenv("REFII_TRACE_CLOCK_READS");
    return value != nullptr && std::strcmp(value, "1") == 0;
  }();
  return enabled || g_trace_clock_reads.load(std::memory_order_relaxed);
}

/// A real-clock slice on this thread: while set, driven-mode reads answer the virtual tick
/// plus the real time elapsed since the slice began, so a guest loop that runs "until now +
/// N ms" on `mftb` gets N ms of real time. The guest's Lua GC driver (`sub_821956A0`) is that
/// loop: with the clock frozen between grants its 2 ms deadline was unreachable and it marked
/// and swept until the host's next frame. Thread-local, POD, never set from a signal handler.
thread_local bool t_real_slice = false;
thread_local uint64_t t_real_slice_base = 0;

/// High-frequency steps a second — `dbl_83319668`, raised from the image's 15.0 to 30.0 during
/// `Game_InitDatabases` (0x82310900); the image bytes are not this number.
constexpr uint64_t kGuestHfStepsPerSecond = 30u;

/// How long without a grant before time resumes on its own, in HF steps.
///
/// The watchdog also fires the moment a title's tick pump reports its HF step open for longer
/// than one step (core/guest_step_sampler.h): the game thread is then blocked on another guest
/// thread, and the host is withholding grants because that very tick is not moving. Frozen,
/// the clock stops the thread it waits on — Fable 3's scene-stream consumer is gated on the
/// frame clock (sub_822A21A8, `dbl_8330E498[slot] < T` from mftb stamps) and its loading
/// screen fades on mftb (sub_823022D0) — so each such wait cost the whole 8-step lapse before
/// it could even start (r2: fence 1464 ms, fade 898 ms). A title that states no steps keeps the
/// 8-step rule.
constexpr uint64_t kGrantWatchdogSteps = 8u;

/// How far the virtual clock may lead real time, in HF steps — bounded to four steps so a
/// low-FPS host frame (15-29 FPS) can drain its exact 2..4 single-step grants sequentially
/// within the frame window without allowing unbounded fast-forward bursts.
constexpr uint64_t kMaxLeadSteps = 4u;

/// The most deferred steps the queue may hold; the excess is dropped and counted in
/// `g_dropped_steps`, so a guest that cannot keep up does not lag permanently.
constexpr uint64_t kMaxPendingSteps = 8u;

/// Whether the watchdog is due: silence for `kGrantWatchdogSteps`, or a stated step blocked
/// beyond `kMaxLeadSteps` step periods (`StepBlocked` measures raw wall ticks).
bool WatchdogDue(uint64_t effective_real, uint64_t raw_real, uint64_t seen_grant, uint64_t step) {
  if (g_time_base_frozen.load(std::memory_order_relaxed)) {
    return false;
  }

  return (effective_real > seen_grant &&
          (effective_real - seen_grant) > (kGrantWatchdogSteps * step)) ||
         refii::pace::StepBlocked(raw_real, kMaxLeadSteps * step);
}

uint64_t HfStepTicks() {
  const uint64_t frequency = ::rex::Clock::GetGuestTickFrequency();
  return frequency / kGuestHfStepsPerSecond;
}

/// True while a released step has not yet completed its 30 Hz HF pass (`refii_bridge_rex_note_guest_step`).
/// When the HF loop is inactive (boot logos, frontend menus, loading screens), expires after one
/// 30 Hz step period; when active, allows up to two step periods before falling back so transitioning
/// out of gameplay never leaves `g_step_in_flight` wedged.
bool StepInFlightAt(uint64_t effective_real, uint64_t step) {
  if (!g_step_in_flight.load(std::memory_order_relaxed)) {
    return false;
  }

  const uint64_t released = g_step_release_real.load(std::memory_order_relaxed);
  const uint64_t last_hf = g_last_hf_step_real.load(std::memory_order_relaxed);
  const bool hf_active =
      last_hf != 0u && effective_real >= last_hf && (effective_real - last_hf) <= (4u * step);
  const uint64_t expiry = hf_active ? (2u * step) : step;
  return effective_real < released || (effective_real - released) < expiry;
}

/// True while the host main thread is in its per-frame `_Process` read pass (`mode == -2`
/// until `mode == -3` or `refii_bridge_rex_advance_time_base`), auto-expiring after two HF
/// step periods (`~66.7 ms`, matching `StepInFlightAt`) so a stalled frame or exception never
/// wedges deferred step release while keeping `GameEntities` (`ProcessPriority = 500`) protected.
bool HostReadActiveAt(uint64_t effective_real, uint64_t step) {
  if (!g_host_read_active.load(std::memory_order_relaxed)) {
    return false;
  }

  const uint64_t started = g_host_read_start_real.load(std::memory_order_relaxed);
  const uint64_t expiry = 2u * step;
  return expiry != 0u && (effective_real < started || (effective_real - started) < expiry);
}

/// Releases at most one deferred HF step if none is currently in flight, the host read window is
/// inactive, and `g_virtual_ticks` remains within `kMaxLeadSteps` of `effective_real`. Caller must
/// hold `g_time_mutex`.
bool TryReleaseStepLocked(uint64_t effective_real, uint64_t step, uint64_t* ticks,
                          uint64_t* pending) {
  if (*pending == 0u || StepInFlightAt(effective_real, step) ||
      HostReadActiveAt(effective_real, step)) {
    return false;
  }

  const uint64_t ceiling = effective_real + (kMaxLeadSteps * step);
  if (*ticks + step > ceiling) {
    return false;
  }

  *ticks += step;
  --(*pending);
  g_step_release_real.store(effective_real, std::memory_order_relaxed);
  g_step_in_flight.store(true, std::memory_order_relaxed);
  return true;
}

/// Attempts to release one queued HF step from `g_pending_steps` into `g_virtual_ticks`.
/// Caller must hold `g_time_mutex`.
void ReleaseQueuedStepLocked(uint64_t effective_real, uint64_t step,
                             uint64_t* out_ticks = nullptr) {
  if (g_time_base_frozen.load(std::memory_order_relaxed)) {
    return;
  }

  uint64_t pending = g_pending_steps.load(std::memory_order_relaxed);
  uint64_t ticks =
      out_ticks != nullptr ? *out_ticks : g_virtual_ticks.load(std::memory_order_relaxed);
  if (pending == 0u || ticks == 0u) {
    return;
  }

  if (TryReleaseStepLocked(effective_real, step, &ticks, &pending)) {
    g_pending_steps.store(pending, std::memory_order_relaxed);
    g_virtual_ticks.store(ticks, std::memory_order_relaxed);
    if (out_ticks != nullptr) {
      *out_ticks = ticks;
    }
  }
}

}  // namespace

extern "C" void refii_bridge_rex_set_time_base_mode(int mode) {
  if (mode == -2) {
    const uint64_t real = ::rex::Clock::QueryGuestTickCount();
    std::lock_guard lock(g_time_mutex);
    g_host_read_start_real.store(EffectiveReal(real), std::memory_order_relaxed);
    g_host_read_active.store(true, std::memory_order_relaxed);
    return;
  }

  if (mode == -3) {
    const uint64_t real = ::rex::Clock::QueryGuestTickCount();
    const uint64_t step = HfStepTicks();
    std::lock_guard lock(g_time_mutex);
    g_host_read_active.store(false, std::memory_order_relaxed);
    if (g_time_base_mode.load(std::memory_order_relaxed) ==
            static_cast<int>(TimeBaseMode::Driven) &&
        step != 0u) {
      ReleaseQueuedStepLocked(EffectiveReal(real), step);
    }
    return;
  }

  if (mode < 0 || mode > 2) {
    return;
  }

  std::lock_guard lock(g_time_mutex);
  if (g_time_base_mode.load(std::memory_order_relaxed) == mode) {
    return;
  }

  // Re-seed on every change: carrying a virtual clock across a mode change would step the
  // guest's whole timeline at the moment of the switch.
  g_virtual_ticks.store(0u, std::memory_order_relaxed);
  g_pending_steps.store(0u, std::memory_order_relaxed);
  g_dropped_steps.store(0u, std::memory_order_relaxed);
  g_last_grant_real.store(0u, std::memory_order_relaxed);
  g_last_seen_real.store(0u, std::memory_order_relaxed);
  g_time_base_frozen.store(false, std::memory_order_relaxed);
  g_frozen_real_ticks.store(0u, std::memory_order_relaxed);
  g_freeze_start_real.store(0u, std::memory_order_relaxed);
  g_step_in_flight.store(false, std::memory_order_relaxed);
  g_step_release_real.store(0u, std::memory_order_relaxed);
  g_last_hf_step_real.store(0u, std::memory_order_relaxed);
  g_host_read_active.store(false, std::memory_order_relaxed);
  g_host_read_start_real.store(0u, std::memory_order_relaxed);
  g_in_lapse = false;
  g_time_base_mode.store(mode, std::memory_order_relaxed);
}

extern "C" int refii_bridge_rex_time_base_mode(void) {
  return g_time_base_mode.load(std::memory_order_relaxed);
}

extern "C" void refii_bridge_rex_time_base_stats(uint64_t* out_capped, uint64_t* out_granted,
                                                 uint64_t* out_watchdog) {
  if (out_capped != nullptr) {
    // Paced mode's held-back reads in the low half; driven mode's DROPPED grants in the high
    // half. A rising drop count means the guest cannot consume its granted rate.
    *out_capped = g_capped_reads.load(std::memory_order_relaxed) |
                  (g_dropped_steps.load(std::memory_order_relaxed) << 32);
  }

  if (out_granted != nullptr) {
    // Granted steps in the low half; the share of clock reads that had to take the lock in the
    // high half, as parts per thousand. A number near zero means the fast path is carrying the
    // traffic; a rising one means the guest is contending with the frame again.
    const uint64_t fast = g_fast_reads.load(std::memory_order_relaxed);
    const uint64_t locked = g_locked_reads.load(std::memory_order_relaxed);
    const uint64_t total = fast + locked;
    const uint64_t permille = total == 0u ? 0u : (locked * 1000u) / total;
    *out_granted = (g_granted_steps.load(std::memory_order_relaxed) & 0xFFFFFFFFULL) |
                   (permille << 32);
  }

  if (out_watchdog != nullptr) {
    // Bits [31:0]: watchdog lapses; bits [62:32]: unconsumed HF step depth (`pending + in_flight`);
    // bit [63]: whether an HF step is currently in flight on the guest thread.
    const uint64_t effective_real = EffectiveReal(::rex::Clock::QueryGuestTickCount());
    const uint64_t step = HfStepTicks();
    const uint64_t in_flight = (step != 0u && StepInFlightAt(effective_real, step)) ? 1u : 0u;
    const uint64_t unconsumed =
        (g_pending_steps.load(std::memory_order_relaxed) + in_flight) & 0x7FFFFFFFULL;
    *out_watchdog = (g_watchdog_lapses.load(std::memory_order_relaxed) & 0xFFFFFFFFULL) |
                    (unconsumed << 32) | (in_flight << 63);
  }
}

/// Grants the guest `steps` high-frequency steps of time. Driven mode only.
extern "C" void refii_bridge_rex_advance_time_base(uint32_t steps) {
  if (g_time_base_mode.load(std::memory_order_relaxed) !=
      static_cast<int>(TimeBaseMode::Driven) || steps == 0u) {
    return;
  }

  const uint64_t step = HfStepTicks();
  if (step == 0u) {
    return;
  }

  const uint64_t real = ::rex::Clock::QueryGuestTickCount();

  std::lock_guard lock(g_time_mutex);
  g_host_read_active.store(false, std::memory_order_relaxed);
  const uint64_t effective_real = EffectiveReal(real);
  uint64_t ticks = g_virtual_ticks.load(std::memory_order_relaxed);
  if (ticks == 0u) {
    ticks = effective_real;
    g_last_seen_real.store(effective_real, std::memory_order_relaxed);
  }

  // Exiting a watchdog lapse resumes normal grant queuing without jumping `g_virtual_ticks`
  // or discarding queued/newly granted steps.
  if (g_in_lapse) {
    g_last_seen_real.store(effective_real, std::memory_order_relaxed);
    g_in_lapse = false;
  }

  // Release at most ONE step now, and only if no previous step is still in flight; any
  // remaining steps stay in `g_pending_steps` and release one-by-one as each 30 Hz HF pass
  // completes (`refii_bridge_rex_note_guest_step`), so `0x82276FA4` never sees `owed > 1`.
  uint64_t pending = g_pending_steps.load(std::memory_order_relaxed) + steps;
  (void)TryReleaseStepLocked(effective_real, step, &ticks, &pending);

  if (pending > kMaxPendingSteps) {
    g_dropped_steps.fetch_add(pending - kMaxPendingSteps, std::memory_order_relaxed);
    pending = kMaxPendingSteps;
  }

  g_pending_steps.store(pending, std::memory_order_relaxed);
  g_virtual_ticks.store(ticks, std::memory_order_relaxed);
  g_last_grant_real.store(effective_real, std::memory_order_relaxed);
  g_granted_steps.fetch_add(steps, std::memory_order_relaxed);
}

extern "C" void refii_bridge_rex_note_guest_step(void) {
  const uint64_t real = ::rex::Clock::QueryGuestTickCount();
  const uint64_t effective_real = EffectiveReal(real);
  g_last_hf_step_real.store(effective_real, std::memory_order_relaxed);

  if (g_time_base_mode.load(std::memory_order_relaxed) !=
      static_cast<int>(TimeBaseMode::Driven)) {
    g_step_in_flight.store(false, std::memory_order_relaxed);
    return;
  }

  const uint64_t step = HfStepTicks();
  if (step == 0u) {
    g_step_in_flight.store(false, std::memory_order_relaxed);
    return;
  }

  std::lock_guard lock(g_time_mutex);
  g_step_in_flight.store(false, std::memory_order_relaxed);
  ReleaseQueuedStepLocked(EffectiveReal(::rex::Clock::QueryGuestTickCount()), step);
}

extern "C" void refii_bridge_rex_set_time_base_frozen(int frozen) {
  const bool want = frozen != 0;
  if (g_time_base_frozen.load(std::memory_order_relaxed) == want) {
    return;
  }

  const uint64_t real = ::rex::Clock::QueryGuestTickCount();
  std::lock_guard lock(g_time_mutex);
  if (g_time_base_frozen.exchange(want, std::memory_order_relaxed) == want) {
    return;
  }

  g_step_in_flight.store(false, std::memory_order_relaxed);
  g_step_release_real.store(0u, std::memory_order_relaxed);
  g_host_read_active.store(false, std::memory_order_relaxed);
  g_host_read_start_real.store(0u, std::memory_order_relaxed);
  if (want) {
    g_freeze_start_real.store(real, std::memory_order_relaxed);
    g_pending_steps.store(0u, std::memory_order_relaxed);
    g_in_lapse = false;
  } else {
    const uint64_t start = g_freeze_start_real.exchange(0u, std::memory_order_relaxed);
    if (start != 0u && real > start) {
      g_frozen_real_ticks.fetch_add(real - start, std::memory_order_relaxed);
    }
    const uint64_t effective_real = EffectiveReal(real);
    g_last_grant_real.store(effective_real, std::memory_order_relaxed);
    g_last_seen_real.store(effective_real, std::memory_order_relaxed);
    g_in_lapse = false;
  }
}

extern "C" void refii_bridge_rex_time_base_real_slice(int on) {
  if (on != 0) {
    t_real_slice_base = ::rex::Clock::QueryGuestTickCount();
    t_real_slice = true;
  } else {
    t_real_slice = false;
  }
}

extern "C" uint64_t refii_bridge_rex_query_guest_tick_count(void) {
  const uint64_t real = ::rex::Clock::QueryGuestTickCount();
  const int mode = g_time_base_mode.load(std::memory_order_relaxed);
  if (mode == static_cast<int>(TimeBaseMode::Off)) {
    return real;
  }

  // Inside a real-clock slice the virtual tick runs at the real rate for this thread only.
  // Never past the value the next grant would produce in practice (a slice is milliseconds,
  // a step is 33), and the reads after the slice fall back to the frozen tick, which the
  // guest loop's owed-step arithmetic never sees mid-slice.
  if (mode == static_cast<int>(TimeBaseMode::Driven) && t_real_slice) {
    const uint64_t current = g_virtual_ticks.load(std::memory_order_relaxed);
    if (current != 0u) {
      return current + (real > t_real_slice_base ? real - t_real_slice_base : 0u);
    }
  }

  const uint64_t step = HfStepTicks();
  if (step == 0u) {
    return real;
  }

  if (mode == static_cast<int>(TimeBaseMode::Paced)) {
    // POD, so first touch cannot allocate (this can run from a signal handler).
    static thread_local uint64_t last_real = 0;

    std::lock_guard lock(g_time_mutex);
    uint64_t ticks = g_virtual_ticks.load(std::memory_order_relaxed);
    if (ticks == 0u || last_real == 0u) {
      if (ticks == 0u) {
        ticks = real;
        g_virtual_ticks.store(ticks, std::memory_order_relaxed);
      }

      last_real = real;
      return ticks;
    }

    uint64_t advance = real > last_real ? real - last_real : 0u;
    if (advance > step) {
      advance = step;
      g_capped_reads.fetch_add(1u, std::memory_order_relaxed);
    }

    last_real = real;
    // Never past real time, and never backwards: a clock already ahead holds until real catches up.
    ticks = std::max(ticks, std::min(ticks + advance, real));

    g_virtual_ticks.store(ticks, std::memory_order_relaxed);
    return ticks;
  }

  // Driven.
  //
  // Fast path, no lock: unless a deferred grant is pending or the watchdog is due, the answer
  // is the current virtual tick. Reading `g_virtual_ticks` unlocked is safe: writers store a
  // complete value under the lock, so a racing reader sees the old tick or the new one.
  {
    const uint64_t effective_real = EffectiveReal(real);
    const uint64_t seen_grant = g_last_grant_real.load(std::memory_order_relaxed);
    const uint64_t current = g_virtual_ticks.load(std::memory_order_relaxed);
    const bool watchdog_due = WatchdogDue(effective_real, real, seen_grant, step);
    const uint64_t ceiling = effective_real + (kMaxLeadSteps * step);
    const bool drain_ready = g_pending_steps.load(std::memory_order_relaxed) != 0u &&
                             !StepInFlightAt(effective_real, step) &&
                             !HostReadActiveAt(effective_real, step) &&
                             (current + step <= ceiling);
    if (current != 0u && !watchdog_due && !drain_ready) {
      if (!g_time_base_frozen.load(std::memory_order_relaxed) &&
          g_last_seen_real.load(std::memory_order_relaxed) != effective_real) {
        g_last_seen_real.store(effective_real, std::memory_order_relaxed);
      }
      if (TraceClockReadsEnabled()) {
        g_fast_reads.fetch_add(1u, std::memory_order_relaxed);
      }
      return current;
    }
  }

  if (TraceClockReadsEnabled()) {
    g_locked_reads.fetch_add(1u, std::memory_order_relaxed);
  }
  std::lock_guard lock(g_time_mutex);
  const uint64_t lock_raw = ::rex::Clock::QueryGuestTickCount();
  const uint64_t effective_real = EffectiveReal(lock_raw);
  uint64_t ticks = g_virtual_ticks.load(std::memory_order_relaxed);
  if (ticks == 0u) {
    ticks = effective_real;
    g_last_grant_real.store(effective_real, std::memory_order_relaxed);
    g_last_seen_real.store(effective_real, std::memory_order_relaxed);
    g_virtual_ticks.store(ticks, std::memory_order_relaxed);
    return ticks;
  }

  // Release deferred grants only once any in-flight step has finished and the host read window is
  // inactive, so mid-step internal `mftb` calls never advance `g_virtual_ticks` before
  // `0x82276FA4` observes the single step.
  ReleaseQueuedStepLocked(effective_real, step, &ticks);

  // Watchdog: with no grant for `kGrantWatchdogSteps`, time resumes at the real rate so guest
  // threads on timed waits are not frozen while the host is not stepping.
  const uint64_t last_grant = g_last_grant_real.load(std::memory_order_relaxed);
  if (WatchdogDue(effective_real, lock_raw, last_grant, step)) {
    const uint64_t seen = g_last_seen_real.load(std::memory_order_relaxed);
    if (effective_real > seen) {
      // THE CLOCK NEVER RUNS BACKWARDS. Releasing grants lets it lead real time by up to
      // `kMaxLeadSteps`; capping a lapse at `real` used to pull such a clock BACK by that lead,
      // up to 66 ms, the moment the host stalled for `kGrantWatchdogSteps`. The guest's own
      // fixed-step loops take time as monotonic — Fable 3's startup loop (sub_82312B80) turned a
      // 17 ms step backwards into a negative owed-step count and spun counting it down for
      // billions of steps, never reaching the next logo. A clock already ahead holds until real
      // time catches up.
      ticks = std::max(ticks, std::min(ticks + (effective_real - seen), effective_real));

      g_virtual_ticks.store(ticks, std::memory_order_relaxed);
    }

    if (!g_in_lapse) {
      g_in_lapse = true;
      g_watchdog_lapses.fetch_add(1u, std::memory_order_relaxed);
    }
  } else {
    g_in_lapse = false;
  }

  g_last_seen_real.store(effective_real, std::memory_order_relaxed);
  return ticks;
}

extern "C" void* refii_bridge_rex_resolve_indirect_function(uint32_t guest_address) {
  return reinterpret_cast<void*>(::rex::ppc::ResolveFunction(guest_address));
}

extern "C" void refii_bridge_rex_ppc_trap(void* context, uint8_t* base, uint16_t trap_type) {
  ::rex::ppc::Trap(*static_cast<PPCContext*>(context), base, trap_type);
}

extern "C" void* refii_bridge_rex_ppc_jump_buffer(uint32_t guest_address) {
  return &::rex::ppc::GetJumpBuffer(guest_address);
}

extern "C" void refii_bridge_rex_ppc_unimplemented(const char* opcode) {
  ::rex::ppc::UnimplementedInstruction(opcode);
}

extern "C" uint32_t refii_bridge_rex_mmio_load32(uint32_t address) {
  return ::rex::ppc::MMIOLoad32(address);
}

extern "C" void refii_bridge_rex_mmio_store32(uint32_t address, uint32_t value) {
  ::rex::ppc::MMIOStore32(address, value);
}

extern "C" void refii_bridge_rex_mmio_narrow_store(uint32_t address, uint32_t size) {
  ::rex::ppc::MMIONarrowStore(address, size);
}

extern "C" const uint8_t* refii_bridge_rex_find_image_section(const void* image, const char* name,
                                                              size_t* size) {
#if defined(_WIN32)
  const auto section = ::rex::platform::FindImageSection(image, name);
  *size = section.size();
  return section.data();
#else
  // Elsewhere the linker names the section's ends, and the payload reads them itself.
  static_cast<void>(image);
  static_cast<void>(name);
  *size = 0;
  return nullptr;
#endif
}

extern "C" int32_t refii_bridge_rex_has_function(uint32_t guest_address) {
  const ::rex::kernel::TitleRuntime* title = ::refii::LoadedTitle();
  return title != nullptr && title->FindFunction(guest_address).has_value() ? 1 : 0;
}

extern "C" uint32_t refii_bridge_rex_allocate_thunk(void* host_function) {
  ::rex::kernel::TitleRuntime* title = ::refii::LoadedTitle();
  if (title == nullptr || host_function == nullptr) {
    return 0;
  }
  const auto address = title->AllocateThunk(reinterpret_cast<PPCFunc*>(host_function));
  if (!address) {
    REXLOG_WARN("no guest address for a host function, {}", address.error().message);
    return 0;
  }
  return *address;
}

namespace {

size_t CopyPathUtf8(const std::filesystem::path& path, char* out, size_t capacity) {
  if (path.empty()) {
    if (out != nullptr && capacity > 0u) {
      out[0] = '\0';
    }
    return 0u;
  }
  const auto u8 = path.u8string();
  if (out != nullptr && capacity > 0u) {
    const size_t n = std::min(u8.size(), capacity - 1u);
    if (n > 0u) {
      std::memcpy(out, u8.data(), n);
    }
    out[n] = '\0';
  }
  return u8.size();
}

}  // namespace

extern "C" size_t refii_bridge_rex_game_data_root(char* out, size_t capacity) {
  ::rex::kernel::TitleRuntime* title = ::refii::LoadedTitle();
  return CopyPathUtf8(title != nullptr ? title->GetTitlePaths().game_root.Get() : std::filesystem::path{},
                      out, capacity);
}

extern "C" size_t refii_bridge_rex_update_data_root(char* out, size_t capacity) {
  ::rex::kernel::TitleRuntime* title = ::refii::LoadedTitle();
  return CopyPathUtf8(title != nullptr ? title->GetTitlePaths().update_root.Get() : std::filesystem::path{},
                      out, capacity);
}

extern "C" int32_t refii_bridge_rex_is_heap_range_free(uint32_t address, uint32_t size,
                                                       uint32_t page_size) {
  auto* memory = ::refii::GuestSpace();
  if (memory == nullptr || size == 0u || page_size == 0u) {
    return 0;
  }
  auto* heap = memory->LookupHeap(address);
  if (heap == nullptr || heap->GetPageSize() != page_size) {
    return 0;
  }

  const uint32_t remainder = size % page_size;
  uint32_t rounded_size = size;
  if (remainder != 0u) {
    const uint32_t delta = page_size - remainder;
    if (size > UINT32_MAX - delta) {
      return 0;
    }
    rounded_size = size + delta;
  }
  if (address > UINT32_MAX - rounded_size) {
    return 0;
  }

  const uint32_t heap_base = heap->GetHeapBase();
  const uint32_t heap_size = heap->GetHeapSize();
  if (address < heap_base || heap_base > UINT32_MAX - heap_size ||
      address + rounded_size > heap_base + heap_size) {
    return 0;
  }

  uint32_t cursor = address;
  const uint32_t end = address + rounded_size;
  while (cursor < end) {
    ::rex::kernel::HeapAllocation info{};
    if (!heap->QueryRegionInfo(cursor, &info) || info.state != 0u || info.region_size == 0u) {
      return 0;
    }
    if (info.region_size >= end - cursor) {
      return 1;
    }
    if (cursor > UINT32_MAX - info.region_size) {
      return 0;
    }
    cursor += info.region_size;
  }
  return 1;
}

extern "C" void refii_bridge_rex_heap_release(uint32_t address) {
  auto* memory = ::refii::GuestSpace();
  if (memory == nullptr) {
    return;
  }
  if (auto* heap = memory->LookupHeap(address)) {
    heap->Release(address);
  }
}

extern "C" uint8_t* refii_bridge_rex_virtual_membase(void) {
  const auto* memory = ::refii::GuestSpace();
  return memory != nullptr ? memory->GetVirtualMembase() : nullptr;
}

extern "C" uint32_t refii_bridge_rex_xthread_guest_object(void) {
  if (!::rex::kernel::KernelThread::IsInThread()) {
    return 0u;
  }
  const auto* thread = ::rex::kernel::KernelThread::GetCallingThread();
  return thread != nullptr ? thread->GetGuestObject() : 0u;
}

namespace {
std::atomic<RefiiGuardedCopyFn> g_guarded_copy_fn{nullptr};
}  // namespace

extern "C" void refii_bridge_set_guarded_copy(RefiiGuardedCopyFn fn) {
  g_guarded_copy_fn.store(fn, std::memory_order_release);
}

extern "C" RefiiGuardedCopyFn refii_bridge_guarded_copy_fn(void) {
  return g_guarded_copy_fn.load(std::memory_order_acquire);
}
