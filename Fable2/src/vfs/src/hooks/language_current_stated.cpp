// THE GUEST'S CURRENT LANGUAGE, STATED. The installed-language table is rebuilt by sub_823826D8
// (disc sub_823737D0), which fills each row's locale code through the XLip code getter
// `sub_82BF31D0(0, index, row, 85)` (disc sub_82BECC38; only caller, TU1 0x82382880 / disc
// 0x82373978: `li r6,0x55; mr r5,r27; mr r4,r21; li r3,0; bl`); the getter `strcpy_s`s the code into
// r5 and returns its length + 1 (`lwz r11,0x14(r31); addi r3,r11,1`), -1 on failure.
// The current index (`dword_83319938`, disc `dword_833197C4`) has four stores in a running game, each
// a midasm here, before the store, with the register it stores:
//   SetLanguage sub_82382C68  0x82382CE4 `stw r31` | disc sub_82373D60 0x82373DDC `stw r31`
//   rebuild reset             0x8238278C `stw r10` (r10 = -1) | disc 0x82373884 `stw r10`
//   rebuild, kept match       0x82382BCC `stw r8`  | disc 0x82373CC4 `stw r8`
//   rebuild, code match       0x82382C1C `stw r8`  | disc 0x82373D14 `stw r8`
// Stated-value key 57 (payload_bridge.h): the current index + 1, 0 for none (-1). The codes are kept
// by index in src/core/culture_state.cpp.
//
// THE LANGUAGE STORED WITH THE PROFILE. The boot (sub_82382D10, disc sub_82373E08) reads the title's
// profile setting 0x63E83FFE through sub_82383D10 (disc sub_82374D58): with one there it hands XLip the
// stored languages (`bl sub_82BF6E08` 0x82383E00, disc `bl sub_82BF09C0` 0x82374E48) and answers 1, else
// 0; the boot then builds the table with "take the console's languages" = that answer inverted
// (0x82382DBC..0x82382DC8, disc 0x82373EB4..0x82373EC0). When the player picked a language in our own
// settings the host states `language_over_profile`, and the read answers 0: the game starts as on a
// profile with no language stored. Nothing is written; the setting stays as the game last wrote it.
#include <cstdint>

#include <rex/cvar.h>
#include <rex/logging.h>

#include "vfs_hooks_private.h"
#include "core/payload_bridge.h"
#include "core/payload_bridge_fable2.h"
#include "hooks/ppc_externs.h"

PPC_EXTERN_FUNC(__imp__rex_XLip_GetLanguageCode);
PPC_EXTERN_FUNC(__imp__rex_Languages_ApplyStored);

REXCVAR_DEFINE_BOOL(language_over_profile, false, "Language",
                    "Start in the console's language even when the profile stores another. Stated by the host.");

namespace {

constexpr uint32_t kCurrentLanguage = 57u;

void StateIndex(PPCRegister& index) {
    const int32_t value = static_cast<int32_t>(index.u32);
    refii_bridge_stated_value(kCurrentLanguage, value >= 0 ? static_cast<uint32_t>(value) + 1u : 0u);
}

}  // namespace

void RefiiLanguageSet(PPCRegister& r31) { StateIndex(r31); }

void RefiiLanguageRebuildReset(PPCRegister& r10) { StateIndex(r10); }

void RefiiLanguageRebuildKept(PPCRegister& r8) { StateIndex(r8); }

void RefiiLanguageRebuildMatched(PPCRegister& r8) { StateIndex(r8); }

REX_EXTERN(rex_XLip_GetLanguageCode) {
    REX_FUNC_PROLOGUE();
    const uint32_t root = ctx.r3.u32;
    const uint32_t index = ctx.r4.u32;
    const uint32_t code = ctx.r5.u32;
    __imp__rex_XLip_GetLanguageCode(ctx, base);
    if (root == 0u && code != 0u && static_cast<int32_t>(ctx.r3.u32) > 0) {
        refii_bridge_culture_code_stated(index, reinterpret_cast<const char*>(base + code));
    }
}

// (user): 1 when the profile stored a language and XLip took it.
REX_EXTERN(rex_Languages_ApplyStored) {
    REX_FUNC_PROLOGUE();
    if (REXCVAR_GET(language_over_profile)) {
        REXLOG_INFO("[language] the language stored with the profile is passed over: the player's setting names one");
        ctx.r3.u64 = 0u;
        return;
    }
    __imp__rex_Languages_ApplyStored(ctx, base);
}
