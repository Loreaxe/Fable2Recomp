#include "hooks/awaited_read.h"

#include <array>
#include <atomic>

#include "core/guest_build.h"
#include "core/guest_state.h"
#include "vfs_hooks_private.h"

// ============================================================================================
// A READ SOMEBODY STANDS AND WAITS FOR DOES NOT WAIT FOR THE STREAMING LIMITS.
//
// Reads from the disc are held back by the object `sub_82B53568` returns: Start (TU1 0x82B54348)
// answers -3 and leaves the read in the queue while more than 3 MB were started in the last 5
// seconds, or while more than 15 MB are read and not taken over by the game. That is right for
// what is fetched ahead. But WaitForCompletion (TU1 0x82B54250) is `while (!GetStatus())
// SleepEx(0, 1)`, and a thread in it can be waiting for a read that may not start: the 3D engine
// thread stood for 5 to 16 seconds inside one draw at Bower Lake, for a mesh behind the first limit.
// The second limit can hold it for good, as that thread is the one that takes the reads over.
//
// Fable 3 has such limits too (10 MB each), and there the game's own WaitForCompletion (TU3 0x82DC8078) first
// clears the read's "counts against the limits" byte. The same is done here for that one read, and
// only once the limits have refused it; they stay as they are for all others. Meshes, texture and
// mesh headers and every other resource opened by hash wait in this one function.
//
// Only Start may clear the byte: it is what counts a read, and the destructor takes off what was
// counted by the same byte. The queue's thread runs Start, so the waiting thread only states its
// request, and wakes that thread, which otherwise looks at a refused read again after 500 ms.
// ============================================================================================
namespace refii::vfs {
namespace {

constexpr refii::guest::Addr kSetEvent{0x822C9388u};

constexpr uint32_t kRequestInterface = 4u;  // the queue's side of the object; Start's `this`
constexpr uint32_t kRequestBuffer = 12u;    // 0 until Start has let the read through
constexpr uint32_t kRequestLimited = 24u;   // byte: the read counts against the limits

constexpr uint32_t kManagerShutdown = 152u;  // byte
constexpr uint32_t kManagerWake = 148u;      // the queue thread's auto-reset event

// More threads than ever wait at once; one that finds no slot waits as the game does.
std::array<std::atomic<uint32_t>, 16> g_awaited{};
std::atomic<uint32_t> g_manager{0u};

bool IsAwaited(uint32_t request) {
  for (const auto& slot : g_awaited) {
    if (slot.load(std::memory_order_acquire) == request) {
      return true;
    }
  }
  return false;
}

void WakeQueueThread(const PPCContext& source_ctx, uint8_t* base) {
  const uint32_t manager = g_manager.load(std::memory_order_acquire);
  if (manager == 0u || LoadGuestU8(base, manager + kManagerShutdown) != 0u) {
    return;
  }
  const uint32_t event = LoadGuestU32(base, manager + kManagerWake);
  PPCFunc* const function = event != 0u ? FindGuestFunction(kSetEvent) : nullptr;
  if (function == nullptr) {
    return;
  }
  PPCContext call_ctx = source_ctx;
  call_ctx.r3.u32 = event;
  call_ctx.ctr.u32 = kSetEvent;
  function(call_ctx, base);
}

}  // namespace

void StateRequestManager(uint32_t manager) {
  g_manager.store(manager, std::memory_order_release);
}

AwaitedRead::AwaitedRead(PPCContext& ctx, uint8_t* base, uint32_t request) {
  if (request == 0u || LoadGuestU32(base, request + kRequestBuffer) != 0u ||
      LoadGuestU8(base, request + kRequestLimited) == 0u) {
    return;
  }
  for (size_t i = 0; i < g_awaited.size(); ++i) {
    uint32_t free = 0u;
    if (g_awaited[i].compare_exchange_strong(free, request, std::memory_order_acq_rel)) {
      request_ = request;
      slot_ = static_cast<int32_t>(i);
      since_ = std::chrono::steady_clock::now();
      WakeQueueThread(ctx, base);
      return;
    }
  }
}

AwaitedRead::~AwaitedRead() {
  if (slot_ < 0) {
    return;
  }
  g_awaited[static_cast<size_t>(slot_)].store(0u, std::memory_order_release);
  const auto waited = std::chrono::duration_cast<std::chrono::milliseconds>(
      std::chrono::steady_clock::now() - since_);
  static std::atomic<uint32_t> long_waits{0u};
  if (waited.count() >= 250) {
    const uint32_t n = long_waits.fetch_add(1u, std::memory_order_relaxed) + 1u;
    if (n <= 16u || (n & (n - 1u)) == 0u) {
      REXLOG_WARN("Refii awaited read: a thread stood {} ms for request 0x{:08X} (#{})",
                  waited.count(), request_, n);
    }
  }
}

}  // namespace refii::vfs

REX_EXTERN(rex_lhVFS_BasicBufferedRequest_Start) {
  REX_FUNC_PROLOGUE();
  constexpr int32_t kRefusedByLimits = -3;
  const PPCRegister self = ctx.r3;
  const uint32_t request = self.u32 - refii::vfs::kRequestInterface;
  __imp__rex_lhVFS_BasicBufferedRequest_Start(ctx, base);
  if (ctx.r3.s32 != kRefusedByLimits || !refii::vfs::IsAwaited(request) ||
      refii::vfs::LoadGuestU32(base, request + refii::vfs::kRequestBuffer) != 0u ||
      refii::vfs::LoadGuestU8(base, request + refii::vfs::kRequestLimited) == 0u) {
    return;
  }

  // Refused, and somebody stands for it. A refusal has counted nothing yet, so the byte may go.
  refii::vfs::StoreGuestU8(base, request + refii::vfs::kRequestLimited, 0u);
  ctx.r3 = self;
  __imp__rex_lhVFS_BasicBufferedRequest_Start(ctx, base);

  static std::atomic<uint32_t> let_through{0u};
  const uint32_t n = let_through.fetch_add(1u, std::memory_order_relaxed) + 1u;
  if (n <= 16u || (n & (n - 1u)) == 0u) {
    REXLOG_INFO("Refii awaited read: request 0x{:08X} was refused by the streaming limits and is "
                "let through (#{}, result {})",
                request, n, ctx.r3.s32);
  }
}
