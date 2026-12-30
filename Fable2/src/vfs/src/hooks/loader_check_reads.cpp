#include "hooks/loader_check_reads.h"

#include "core/guest_address.h"
#include "core/loader_check.h"
#include "vfs_hooks_private.h"

// What the loader check is told of Fable 2's reads (core/loader_check.h). lhResourceManager_Open is
// (hash, request** out, offset, size, ..), size -1 for the rest of the file; the request it hands out is
// the one FindAndCreateStream made. A caller takes the bytes with GetResultBuffer, which answers the
// buffer's address as soon as the read has not failed: GetStatus says whether it is finished.
namespace refii::vfs {
namespace {

bool IsOn() { return refii_loader_check_mode() != REFII_LOADER_CHECK_OFF; }

thread_local LoaderCheckOpen* t_open = nullptr;

}  // namespace

LoaderCheckOpen::LoaderCheckOpen(const PPCContext& entry)
    : on_(IsOn()),
      outer_(t_open),
      hash_(entry.r3.u32),
      out_(entry.r4.u32),
      offset_(entry.r5.u32),
      size_(entry.r6.u32),
      caller_(static_cast<uint32_t>(entry.lr)) {
  if (on_) {
    t_open = this;
  }
}

LoaderCheckOpen::~LoaderCheckOpen() {
  if (on_) {
    t_open = outer_;
  }
}

void LoaderCheckOpen::Done(const PPCContext& ctx, uint8_t* base) const {
  if (on_ && ctx.r3.u32 != 0u && out_ != 0u) {
    refii_loader_check_opened(LoadGuestU32(base, out_), hash_, offset_, size_, caller_, queued_ ? 1 : 0);
  }
}

void NoteRequestCreated(uint32_t request) {
  if (request != 0u && IsOn()) {
    refii_loader_check_created(request);
  }
}

void NoteRequestSubmitted() {
  if (!IsOn()) {
    return;
  }
  if (t_open != nullptr) {
    t_open->queued_ = true;
  }
  refii_loader_check_submitted(t_open != nullptr ? 1 : 0);
}

LoaderCheckWait::LoaderCheckWait(uint32_t request) : request_(IsOn() ? request : 0u) {
  if (request_ != 0u) {
    since_ = std::chrono::steady_clock::now();
  }
}

LoaderCheckWait::~LoaderCheckWait() {
  if (request_ != 0u) {
    const auto stood = std::chrono::steady_clock::now() - since_;
    refii_loader_check_waited(
        request_, static_cast<uint64_t>(std::chrono::duration_cast<std::chrono::nanoseconds>(stood).count()));
  }
}

void NoteRequestBytes(const PPCContext& entry, uint8_t* base) {
  const uint32_t request = entry.r4.u32;
  if (refii_loader_check_mode() != REFII_LOADER_CHECK_COMPARE ||
      refii_loader_check_wants_bytes(request) == 0) {
    return;
  }
  const uint32_t buffer = LoadGuestU32(base, entry.r3.u32);
  if (buffer == 0u) {
    return;
  }
  PPCContext call = entry;
  call.r3.u32 = request;
  __imp__rex_lhVFS_BasicBufferedRequest_GetStatus(call, base);
  if (call.r3.u32 == 0u) {
    return;
  }
  call = entry;
  call.r3.u32 = request;
  __imp__rex_lhResourceWrapper_GetSize(call, base);
  refii_loader_check_bytes(request, refii::GuestAt(base, buffer), call.r3.u32);
}

}  // namespace refii::vfs
