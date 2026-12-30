// The title from its launch to its unload, for the host's own threads.
//
// refii::LoadedTitle() (core/title_access.h) answers as soon as the SDK begins to load, before the
// title's saves, users and guide exist, and until its unload ends, when they are gone again. A guest
// thread never sees either state. The shell's frame and a quit do, so they ask here.
#pragma once

#include <rex/kernel/title_runtime.h>

#include <mutex>
#include <shared_mutex>
#include <utility>

namespace refii {

std::shared_mutex& RunningTitleMutex();
rex::kernel::TitleRuntime*& RunningTitleSlot();

/// Stated by the app: the title at OnTitleLaunch, nullptr at OnTitleUnload. Waits for the calls below.
inline void SetRunningTitle(rex::kernel::TitleRuntime* title) {
  const std::unique_lock lock(RunningTitleMutex());
  RunningTitleSlot() = title;
}

/// Calls `ask` with the running title, which stays until `ask` returns. False with none running. `ask`
/// must not wait for the guest.
template <typename Ask>
bool WithRunningTitle(Ask&& ask) {
  const std::shared_lock lock(RunningTitleMutex());
  rex::kernel::TitleRuntime* const title = RunningTitleSlot();
  if (title == nullptr) {
    return false;
  }
  std::forward<Ask>(ask)(*title);
  return true;
}

}  // namespace refii
