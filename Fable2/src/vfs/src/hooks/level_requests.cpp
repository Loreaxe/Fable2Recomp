// Fable 2: a level change asked for while another one runs waits for it. Why, the rule and the addresses
// of both builds are in core/level_requests.h.
//
// NOT ON A CO-OP JOINER. Its level changes come from the host (message 0x11A), which waits for the joiner
// in turn: whether one may be kept there without both waiting for each other takes a test with two players.
// The host's are kept, a joiner or not: its change orders the joiner's load (0x11A), reports its arrival
// (0x11F) and waits for the joiner (0x120), all within the change that runs (core/level_requests.h).
// The joiner's handler of 0x11A does not take a load off that still runs, so a second must not reach it.

#include "hooks/level_requests.h"

#include <algorithm>
#include <cstdint>
#include <cstring>
#include <string>

#include "core/level_requests.h"
#include "core/refii_mod.h"
#include "core/rex_log.h"
#include "hooks/game_flow_stated.h"

REX_EXTERN(__imp__rex_World_RequestLevelChange);
REX_EXTERN(rex_lhCharString_CtorFromCStr);
REX_EXTERN(rex_lhCharString_Dtor);
extern "C" int32_t RefiiCoopIsJoiner(uint8_t* base);

namespace {

namespace requests = refii::level_requests;
using refii::mods::CallVirtual;
using refii::mods::Frame;
using refii::mods::LoadU32;
using refii::mods::StoreU32;

constexpr size_t kMostText = 255u;
constexpr uint32_t kMostModes = 64u;

/// World_RequestLevelChange (game's level holder, world, level, entrance, how), the names as CCharString*.
struct Request {
  uint32_t holder = 0u;
  std::string names[3];
  uint32_t how = 0u;
};

requests::Waiting<Request> g_waiting;

bool Plausible(uint32_t at) { return at >= 0x10000u && at < 0xC0000000u; }

/// The text of the CCharString at `string` (its rep's first word is the text; no rep is the empty one).
std::string Text(const uint8_t* base, uint32_t string) {
  const uint32_t rep = Plausible(string) ? LoadU32(base, string) : 0u;
  const uint32_t text = Plausible(rep) ? LoadU32(base, rep) : 0u;
  if (!Plausible(text)) {
    return {};
  }
  const char* chars = reinterpret_cast<const char*>(refii::GuestAt(base, text));
  return std::string(chars, strnlen(chars, kMostText));
}

/// Whether a level change that has begun is on `flow`, also under another mode. The game's own
/// Debug.IsLevelLoading asks the top mode for its type; here every mode is asked, in the same way.
bool Runs(const PPCContext& ctx, uint8_t* base, uint32_t flow) {
  uint32_t modes[kMostModes];
  const uint32_t count = std::min(refii::vfs::StatedGameFlowCommands(flow, modes, kMostModes), kMostModes);
  for (uint32_t i = 0; i < count; ++i) {
    PPCContext work = Frame(ctx);
    if (Plausible(modes[i]) && CallVirtual(work, base, modes[i], requests::kTypeSlot) &&
        requests::Runs(work.r3.u32, LoadU32(base, modes[i] + requests::kStepOffset))) {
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
    rex_lhCharString_CtorFromCStr(work, base);
  }
  work = ctx;
  work.r1.u32 = frame;
  work.r3.u32 = request.holder;
  work.r4.u32 = strings[0];
  work.r5.u32 = strings[1];
  work.r6.u32 = strings[2];
  work.r7.u32 = request.how;
  __imp__rex_World_RequestLevelChange(work, base);
  for (const uint32_t string : strings) {
    work = ctx;
    work.r1.u32 = frame;
    work.r3.u32 = string;
    rex_lhCharString_Dtor(work, base);
  }
  REXLOG_INFO("Refii level requests: the kept request for {}/{} goes on", request.names[0], request.names[1]);
}

}  // namespace

REX_EXTERN(rex_World_RequestLevelChange) {
  const uint32_t flow = refii::vfs::StatedGameFlow();
  if (flow == 0u || RefiiCoopIsJoiner(base) != 0) {
    __imp__rex_World_RequestLevelChange(ctx, base);
    return;
  }
  Request request{ctx.r3.u32, {Text(base, ctx.r4.u32), Text(base, ctx.r5.u32), Text(base, ctx.r6.u32)}, ctx.r7.u32};
  const std::string name = request.names[0] + "/" + request.names[1];
  const auto answer = g_waiting.Ask(flow, Runs(ctx, base, flow), std::move(request),
                                    [&](const Request& kept) { Issue(ctx, base, kept); });
  if (answer == decltype(g_waiting)::Answer::kGoOn) {
    __imp__rex_World_RequestLevelChange(ctx, base);
    return;
  }
  REXLOG_INFO("Refii level requests: {} {}: another level change runs", name,
              answer == decltype(g_waiting)::Answer::kKept ? "waits" : "is refused, too many wait");
}

void refii::vfs::PumpLevelRequests(PPCContext& ctx, uint8_t* base) {
  if (g_waiting.Empty()) {
    return;
  }
  const uint32_t flow = StatedGameFlow();
  const size_t dropped =
      g_waiting.Tick(flow, Runs(ctx, base, flow), [&](const Request& kept) { Issue(ctx, base, kept); });
  if (dropped != 0u) {
    REXLOG_INFO("Refii level requests: {} dropped, their game has ended", dropped);
  }
}
