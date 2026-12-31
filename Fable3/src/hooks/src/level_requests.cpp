// Fable 3: a level change asked for while another one runs waits for it. Why, the rule and the addresses
// of both builds are in core/level_requests.h.
//
// Debug.LoadLevel already waits by itself: it fills one slot (TU3 0x8235D570 / disc 0x82355108), which the
// play mode empties once it is on top again. Debug.ReloadCurrentLevel and Layers.ActivateScenario ask at once.
//
// NOT ON A CO-OP JOINER. Its level changes come from the host, whose message takes a running one off the
// stack itself (TU3 sub_82375C78) before it asks; what is right there takes a test with two players.
// The host's are kept, a joiner or not: its change orders the joiner's load (0xF1), reports its arrival
// (0xF4) and waits for the joiner (0xF5), all within the change that runs (core/level_requests.h).

#include "level_requests.h"

#include <cstdint>
#include <cstring>
#include <string>

#include "core/level_requests.h"
#include "core/rex_log.h"
#include "../../vfs/include/fable3_guest_build.h"
#include "mod_seam.h"

REX_EXTERN(__imp__rex_World_RequestLevelChange);
REX_EXTERN(rex_lhCharString_Ctor);
REX_EXTERN(rex_lhCharString_Dtor);
REX_EXTERN(rex_Network_IsClient);

namespace {

namespace requests = refii::level_requests;
using refii::fable3::seam::Byte;
using refii::fable3::seam::CallSlot;
using refii::fable3::seam::Frame;
using refii::fable3::seam::Plausible;
using refii::fable3::seam::StoreU32;
using refii::fable3::seam::Word;

const refii::guest::Addr kGame{0x83597034u};

constexpr size_t kMostText = 255u;
constexpr uint32_t kMostModes = 64u;
/// The ninth argument, a byte, in the caller's frame (`lbz r11, 0xD0+0x57(r1)` 0x8235D4F0).
constexpr uint32_t kNinth = 0x57u;

/// (the game's level holder, world, level, entrance, how, two flags, a place, one flag), the names as
/// CCharString*. The place (r10) is stated only by the joiner's message.
struct Request {
  uint32_t holder = 0u;
  std::string names[3];
  uint32_t how = 0u;
  uint32_t flags[2] = {0u, 0u};
  uint8_t last = 0u;
};

requests::Waiting<Request> g_waiting;

/// The mode stack of the game on show, as the request itself finds it (0x8235D428..0x8235D454).
uint32_t Stack(const uint8_t* base) {
  return Word(base, Word(base, Word(base, Word(base, kGame) + 0xCu) + 0x30u) + 4u);
}

std::string Text(const uint8_t* base, uint32_t string) {
  const uint32_t text = Word(base, Word(base, string));
  if (!Plausible(text)) {
    return {};
  }
  const char* chars = reinterpret_cast<const char*>(refii::GuestAt(base, text));
  return std::string(chars, strnlen(chars, kMostText));
}

/// Whether a level change that has begun is on `stack`, also under another mode. Each mode answers its
/// type through its own slot 1, as the game asks the top one; the list itself is read, because the game
/// has a way only to the top (`*(list)` its head, +4 of a node the one below, +8 the mode).
bool Runs(const PPCContext& ctx, uint8_t* base, uint32_t stack) {
  const uint32_t count = Word(base, stack + 4u);
  uint32_t node = Word(base, stack);
  for (uint32_t i = 0; i < count && i < kMostModes; ++i) {
    node = Word(base, node + 4u);
    const uint32_t mode = Word(base, node + 8u);
    PPCContext work = Frame(ctx);
    if (Plausible(mode) && CallSlot(work, base, mode, requests::kTypeSlot) &&
        requests::Runs(work.r3.u32, Word(base, mode + requests::kStepOffset))) {
      return true;
    }
  }
  return false;
}

void Issue(const PPCContext& ctx, uint8_t* base, const Request& request) {
  PPCContext work = Frame(ctx, 0x600u);
  const uint32_t frame = work.r1.u32;
  uint32_t strings[3];
  for (uint32_t i = 0; i < 3u; ++i) {
    const uint32_t text = frame + 0x100u + (i * (static_cast<uint32_t>(kMostText) + 1u));
    std::memcpy(refii::GuestAt(base, text), request.names[i].c_str(), request.names[i].size() + 1u);
    strings[i] = frame + 0x80u + (i * 4u);
    StoreU32(base, strings[i], 0u);
    work = ctx;
    work.r1.u32 = frame;
    work.r3.u32 = strings[i];
    work.r4.u32 = text;
    work.r5.u32 = 0xFFFFFFFFu;
    rex_lhCharString_Ctor(work, base);
  }
  work = ctx;
  work.r1.u32 = frame;
  work.r3.u32 = request.holder;
  work.r4.u32 = strings[0];
  work.r5.u32 = strings[1];
  work.r6.u32 = strings[2];
  work.r7.u32 = request.how;
  work.r8.u32 = request.flags[0];
  work.r9.u32 = request.flags[1];
  work.r10.u32 = 0u;
  refii::GuestByte(base, frame + kNinth) = request.last;
  __imp__rex_World_RequestLevelChange(work, base);
  const bool taken = (work.r3.u32 & 0xFFu) != 0u;
  for (const uint32_t string : strings) {
    work = ctx;
    work.r1.u32 = frame;
    work.r3.u32 = string;
    rex_lhCharString_Dtor(work, base);
  }
  REXLOG_INFO("Refii level requests: the kept request for {}/{} {}", request.names[0], request.names[1],
              taken ? "goes on" : "was refused by the game, which has no such level");
}

bool OnClient(const PPCContext& ctx, uint8_t* base) {
  PPCContext work = Frame(ctx);
  rex_Network_IsClient(work, base);
  return (work.r3.u32 & 0xFFu) != 0u;
}

}  // namespace

/// Returns 1 when the change was taken, 0 when the game has no such level. No caller that can meet a
/// running change reads it, so a kept request answers 1.
REX_EXTERN(rex_World_RequestLevelChange) {
  const uint32_t stack = Stack(base);
  if (stack == 0u || ctx.r10.u32 != 0u || OnClient(ctx, base)) {
    __imp__rex_World_RequestLevelChange(ctx, base);
    return;
  }
  Request request{ctx.r3.u32,
                  {Text(base, ctx.r4.u32), Text(base, ctx.r5.u32), Text(base, ctx.r6.u32)},
                  ctx.r7.u32,
                  {ctx.r8.u32, ctx.r9.u32},
                  Byte(base, ctx.r1.u32 + kNinth)};
  const std::string name = request.names[0] + "/" + request.names[1];
  const auto answer = g_waiting.Ask(stack, Runs(ctx, base, stack), std::move(request),
                                    [&](const Request& kept) { Issue(ctx, base, kept); });
  if (answer == decltype(g_waiting)::Answer::kGoOn) {
    __imp__rex_World_RequestLevelChange(ctx, base);
    return;
  }
  const bool kept = answer == decltype(g_waiting)::Answer::kKept;
  REXLOG_INFO("Refii level requests: {} {}: another level change runs", name,
              kept ? "waits" : "is refused, too many wait");
  ctx.r3.u64 = kept ? 1u : 0u;
}

void refii::fable3::PumpLevelRequests(PPCContext& ctx, uint8_t* base) {
  if (g_waiting.Empty()) {
    return;
  }
  const uint32_t stack = Stack(base);
  const size_t dropped = g_waiting.Tick(stack, stack != 0u && Runs(ctx, base, stack),
                                        [&](const Request& kept) { Issue(ctx, base, kept); });
  if (dropped != 0u) {
    REXLOG_INFO("Refii level requests: {} dropped, their game has ended", dropped);
  }
}
