// The parts of the ReXGlue 0.16 move that are not done yet, each behind one switch.
//
// A switch that is 0 means the part is LEFT OUT, not replaced: reaching it says so in the log as an
// error and the call fails. Each goes to 1 in the step that ports it, and the switch goes with it.
//
//   REFII_CLASSIC_GPU     the guest may draw through a graphics driver of the SDK (Classic). On, it
//                         does so only when the title's config names one (gpu.driver, "none" unless
//                         stated). It needs our own SDK branch: a frame kept without a window, a
//                         resolve the CPU reads, an optional driver. Off: none is started.
//
// One switch works the other way round:
//
//   REFII_TRIAL_SAVES     on, the guest may only write to a folder marked as a trial folder
//                         (core/save_guard.h), and no title starts without one. Off unless a trial
//                         build asks for it (cmake/refii_trial_016.cmake): what a player gets writes
//                         to the host's own folders. Packaging refuses a library built with it.
#pragma once

#include <atomic>

#ifndef REFII_TRIAL_SAVES
#define REFII_TRIAL_SAVES 0
#endif
#ifndef REFII_CLASSIC_GPU
#define REFII_CLASSIC_GPU 1
#endif

/// Says once per call site that a part of the move was reached that is not there yet.
#define REFII_LEFT_OUT(switch_name, what)                                                         \
  do {                                                                                            \
    static std::atomic_flag refii_said_ = ATOMIC_FLAG_INIT;                                       \
    if (!refii_said_.test_and_set(std::memory_order_relaxed)) {                                   \
      REXLOG_ERROR("Refii: {} is left out of this build (" switch_name " is off); the call fails", \
                   what);                                                                         \
    }                                                                                             \
  } while (0)
