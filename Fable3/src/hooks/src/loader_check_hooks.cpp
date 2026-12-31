// refii - what the loader check (core/loader_check.h) is told of Fable 3's reads. Every hook runs the
// guest's own body and changes nothing; while the check is off that is all it does.
//
// Addresses are the Fable 3 TU3 IDB; the disc's are in the config rows. sub_83165AF0(hash, request** out,
// offset, size, ..) opens a resource by hash, size -1 for the rest of the file, and hands out the request
// sub_82DC7B40 made (vtable 0x820FE0B8). A caller takes the bytes with slot 5, which answers the buffer's
// address as soon as the read has not failed: slot 3 says whether it is finished, slot 6 its size. A file
// whose bytes are in memory gets another class of request: finished from the start, though the queue gets
// it too, and never compared.

#include <chrono>
#include <cstdint>
#include <cstring>

#include "core/guest_address.h"
#include "core/loader_check.h"
#include "core/loader_guest.h"
#include "core/rex_ppc.h"

REX_EXTERN(__imp__rex_ResourceManager_OpenByHash);
REX_EXTERN(__imp__rex_ResourceManager_CreateRequest);
REX_EXTERN(__imp__rex_RequestManager_Submit);
REX_EXTERN(__imp__rex_BufferedRequest_WaitForCompletion);
REX_EXTERN(__imp__rex_BufferedRequest_GetResultBuffer);
REX_EXTERN(__imp__rex_BufferedRequest_GetStatus);
REX_EXTERN(__imp__rex_BufferedRequest_GetSize);

namespace {

/// Set while this thread is inside an open by hash: whether that open has queued a request.
thread_local bool* t_queued = nullptr;

bool IsOn() { return refii_loader_check_mode() != REFII_LOADER_CHECK_OFF; }

uint32_t LoadGuestU32(const uint8_t* base, uint32_t address) {
  uint32_t value = 0u;
  std::memcpy(&value, refii::GuestAt(base, address), sizeof(value));
  return __builtin_bswap32(value);
}

}  // namespace

REX_EXTERN(rex_ResourceManager_OpenByHash) {
  const refii::loader::OpenByHash stated(ctx.r3.u32, ctx.r4.u32);
  if (!IsOn()) {
    __imp__rex_ResourceManager_OpenByHash(ctx, base);
    return;
  }
  const uint32_t hash = ctx.r3.u32;
  const uint32_t out = ctx.r4.u32;
  const uint32_t offset = ctx.r5.u32;
  const uint32_t size = ctx.r6.u32;
  const auto caller = static_cast<uint32_t>(ctx.lr);

  bool queued = false;
  bool* const outer = t_queued;
  t_queued = &queued;
  __imp__rex_ResourceManager_OpenByHash(ctx, base);
  t_queued = outer;
  if (ctx.r3.u32 != 0u && out != 0u) {
    refii_loader_check_opened(LoadGuestU32(base, out), hash, offset, size, caller, queued ? 1 : 0);
  }
}

REX_EXTERN(rex_ResourceManager_CreateRequest) {
  const uint32_t out = ctx.r3.u32;
  __imp__rex_ResourceManager_CreateRequest(ctx, base);
  if (out != 0u && IsOn()) {
    const uint32_t request = LoadGuestU32(base, out);
    if (request != 0u) {
      refii_loader_check_created(request);
    }
  }
}

REX_EXTERN(rex_RequestManager_Submit) {
  __imp__rex_RequestManager_Submit(ctx, base);
  if (IsOn()) {
    if (t_queued != nullptr) {
      *t_queued = true;
    }
    refii_loader_check_submitted(t_queued != nullptr ? 1 : 0);
  }
}

REX_EXTERN(rex_BufferedRequest_WaitForCompletion) {
  if (!IsOn()) {
    __imp__rex_BufferedRequest_WaitForCompletion(ctx, base);
    return;
  }
  const uint32_t request = ctx.r3.u32;
  const auto since = std::chrono::steady_clock::now();
  __imp__rex_BufferedRequest_WaitForCompletion(ctx, base);
  const auto stood = std::chrono::steady_clock::now() - since;
  refii_loader_check_waited(
      request, static_cast<uint64_t>(std::chrono::duration_cast<std::chrono::nanoseconds>(stood).count()));
}

REX_EXTERN(rex_BufferedRequest_GetResultBuffer) {
  const uint32_t out = ctx.r3.u32;
  const uint32_t request = ctx.r4.u32;
  __imp__rex_BufferedRequest_GetResultBuffer(ctx, base);
  if (refii_loader_check_mode() != REFII_LOADER_CHECK_COMPARE ||
      refii_loader_check_wants_bytes(request) == 0) {
    return;
  }
  const uint32_t buffer = LoadGuestU32(base, out);
  if (buffer == 0u) {
    return;
  }
  PPCContext call = ctx;
  call.r3.u32 = request;
  __imp__rex_BufferedRequest_GetStatus(call, base);
  if (call.r3.u32 == 0u) {
    return;
  }
  call = ctx;
  call.r3.u32 = request;
  __imp__rex_BufferedRequest_GetSize(call, base);
  refii_loader_check_bytes(request, refii::GuestAt(base, buffer), call.r3.u32);
}
