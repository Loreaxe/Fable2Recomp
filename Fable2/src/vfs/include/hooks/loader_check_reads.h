#pragma once

#include <chrono>
#include <cstdint>

#include "core/rex_ppc.h"

// Fable 2's side of the loader check (core/loader_check.h): what its hooks state. Every call returns
// at once while the check is off, and none changes what the guest does.
namespace refii::vfs {

// Stands for one lhResourceManager_Open, the open by hash; Done states the request it handed out.
class LoaderCheckOpen {
 public:
  explicit LoaderCheckOpen(const PPCContext& entry);
  ~LoaderCheckOpen();
  LoaderCheckOpen(const LoaderCheckOpen&) = delete;
  LoaderCheckOpen& operator=(const LoaderCheckOpen&) = delete;
  void Done(const PPCContext& ctx, uint8_t* base) const;

 private:
  const bool on_;
  LoaderCheckOpen* const outer_;
  const uint32_t hash_, out_, offset_, size_, caller_;
  bool queued_ = false;

  friend void NoteRequestSubmitted();
};

void NoteRequestCreated(uint32_t request);
void NoteRequestSubmitted();

// Stands for as long as the calling thread waits for `request`.
class LoaderCheckWait {
 public:
  explicit LoaderCheckWait(uint32_t request);
  ~LoaderCheckWait();
  LoaderCheckWait(const LoaderCheckWait&) = delete;
  LoaderCheckWait& operator=(const LoaderCheckWait&) = delete;

 private:
  const uint32_t request_;
  std::chrono::steady_clock::time_point since_{};
};

// The guest's own GetResultBuffer(out, request) has answered.
void NoteRequestBytes(const PPCContext& entry, uint8_t* base);

}  // namespace refii::vfs
