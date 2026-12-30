// A CO-OP JOIN THAT FAILS WHILE THE MAIN MENU IS UP.
//
// `CNetworkManager_LeaveSession` (TU1 0x8233E668 / disc 0x823210D8; r3 the network manager) ends a
// session. With no peer yet (+0x64 is 0), a link that was asked for (byte +0x6E) and a join still
// pending (byte +0x530 of the Live session, set when the host's "approved" arrives) it takes its
// "co-op failed" arm: it clears the join, then quits the running game to the front end with
// GUI_SCREEN_COOP_FAILED:
//     TU1  8233E73C  lwz r11, dword_83496AB8@l(r6)   ; the running game
//          8233E740  lwz r30, 0xC(r11)
//     disc the same through dword_83496920
// A player who joins from the main menu has no running game, so the first load reads guest 0xC.
//
// The title has the right answer for a join that fails there: the host's "not hosting" (TU1
// `XboxLive_ProcessJoinResponse`, case 3) runs `sub_822EE9C0(live)`, which ends the session and stops
// a start that was pending, and opens the front end's GUI_SCREEN_COOP_FAILED box through
// `sub_8230FE48`. The lost link gets that answer here. With a game running the shipped arm runs.
#include <cstdint>

#include "core/rex_log.h"

#include "core/guest_build.h"
#include "core/refii_mod.h"
#include "hooks/gui_screen_stub_support.h"
#include "hooks/ppc_externs.h"
#include "vfs_hooks_private.h"

extern "C" REX_FUNC(__imp__rex_CNetworkManager_LeaveSession);

using namespace refii::vfs::stub;
using refii::guest::Address;
using refii::mods::LoadU32;

namespace {

uint8_t& Byte(uint8_t* base, uint32_t address) { return *refii::GuestAt(base, address); }

}  // namespace

REX_EXTERN(rex_CNetworkManager_LeaveSession) {
  REX_FUNC_PROLOGUE();
  const uint32_t net = ctx.r3.u32;
  const bool game = LoadU32(base, Address(0x83496AB8u)) != 0u;
  if (game || LoadU32(base, net + 0x64u) != 0u || Byte(base, net + 0x6Eu) == 0u) {
    __imp__rex_CNetworkManager_LeaveSession(ctx, base);
    return;
  }
  const Scratch s = Claim(ctx);
  const uint32_t live = Call(ctx, base, s.frame, 0x8217EB08u, {});
  if (!Plausible(live) || Byte(base, live + 0x530u) == 0u) {
    return;  // Nothing was being joined, which is where the shipped body ends too.
  }
  Byte(base, net + 0x37u) = 0u;
  Byte(base, net + 0xDAu) = 0u;
  Byte(base, live + 0x530u) = 0u;
  Call(ctx, base, s.frame, 0x822EE9C0u, {live});
  const uint32_t name = s.data;
  const uint32_t empty = s.data + 4u;
  Call(ctx, base, s.frame, 0x8222CED0u, {empty, Address(0x82000CA0u), 0xFFFFFFFFu});
  Call(ctx, base, s.frame, 0x8222CED0u, {name, Address(0x820A05E4u), 0xFFFFFFFFu});
  Call(ctx, base, s.frame, 0x8230FE48u, {name, 0u, 0u, empty});
  Call(ctx, base, s.frame, 0x82214DD8u, {name});
  Call(ctx, base, s.frame, 0x82214DD8u, {empty});
  REXLOG_INFO("Refii co-op: the link to the host was lost before a game was running; the join ends at the main menu");
}
