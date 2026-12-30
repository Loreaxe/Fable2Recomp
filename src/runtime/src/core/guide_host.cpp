// The guest's guide requests and its couch players' sign-in (core/guide_host.h).
#include "core/guide_host.h"

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstdint>
#include <cstring>
#include <deque>
#include <mutex>
#include <optional>
#include <string>

#include <rex/xam/local_users.h>

#include <achievement/achievement_runtime.h>

#include "core/rex_log.h"
#include "core/running_title.h"

// PLAYER TWO ON THE SHARED PROFILE. Local co-op is one profile and one save set, so when a title asks
// to sign a second player in (XamShowSigninUI) the next connected pad's user is signed in LOCALLY to
// the same profile: the same settings, the same saves, never Live. The SDK keeps the users
// (rex/xam/local_users.h) and gives each an XUID of its own, because both titles tell users apart by
// XUID (Fable 3 maps an XUID back to its user by the low word, TU3 sub_8236AFA0
// `LODWORD(v13.xuid) == a2` 0x8236B058; Fable 2 keeps it on the Player, lhSceneNode_Create 0x82389AD8).
//
// WHO SIGNS IN: the user the title's own ask names. XamShowSigninUI names none, but both titles ask
// for one user and test that user after: Fable 2 `sub_82882AD8(user)` (TU1 / disc `sub_828867C0`,
// `1 << a1 & dword_83496A70` 0x82882B04 / 0x82882B98) with the co-op screen's +0x12C - player two's
// Player's +0x28, the pad that joined (`sub_82264230(netmgr, 2)` / `lwz r11,0x28(r3)` / `stw
// r11,0x12C(r31)` 0x8243770C..0x82437724); Fable 3's drop-in join `sub_82459A80(user, ..)` / disc
// `sub_8243A190` (the pad that pressed START) calls `sub_8236B410(.., user, ..)` 0x82459B30 and then
// tests that user's record 0x82459B54. The title's hooks state that user around their ask
// (RefiiXamSigninAskFor); with none stated the lowest connected pad not signed in is signed in.
//
// SIGNED OUT WHEN ITS PAD GOES. A user signed in here is signed out once its pad has been disconnected
// for kSignOutAfter (the shell states every pad's connection each frame, RefiiXamNotePad): the user's
// state drops to 0 and XN_SYS_SIGNINCHANGED goes out, as when a profile signs out at the dashboard.
// Each title then takes the change its own way - Fable 2 rebuilds its signed-in mask from
// XamUserGetSigninState (`sub_82184DA8` case 0xA, 0x82184FB4..0x82185054), Fable 3 re-reads its user
// records (`sub_821881C0` 0x82188240 -> `sub_8236B788`, then `+25` for the session's names,
// `sub_82197320` 0x82197378) - and the player plays on unsigned, as one who chose to continue without
// signing in; the title's next ask (Fable 2's co-op X, Fable 3's next drop-in) signs them in again.
// Player one (user 0, the profile's own, and the online user below) is never signed out.
//
// THE LIVE SIGN-IN IS PLAYER ONE'S. The title hosts its online session for the user of the pad that
// started the game, and only for a user signed in to Live who holds XPRIVILEGE_MULTIPLAYER_SESSIONS:
// Fable 3 TU3 START accept `stw r4,dword_832DF7BC` 0x82319C58, then the presence's user
// `lwz r4,dword_832DF7BC` / `bl sub_82536BF8` 0x82319C14..0x82319C1C, which fails on
// `XUserCheckPrivilege(user, 0xFE)` 0x82536D88; CNetLiveManager::CreateSession sub_8236A2A8 tests
// `XamUserGetSigninState(user) == 2` and the privilege again. Fable 2 the same (TU1 the title's accept
// `stw r29,dword_83496AF8` 0x826E30DC, presence user 0x826E3360..0x826E3364, privilege 0x822F9A3C). So
// the profile's Live sign-in goes with the user the title's START accept names
// (RefiiXamPlayerOneUser, default 0); every other signed-in user is local. XUIDs do not move.
//
// A MOVED SIGN-IN IS A SIGN-IN CHANGE, and the SDK says so to the title. Fable 3 keeps each user's
// state in its records (TU3 sub_8236B788 / disc sub_82364ED8: +0 = state 2, +1 = state 1, +2 = guest),
// re-read only on that notification (TU3 sub_821881C0 0x82188240, disc sub_821882E8 0x82188358). The
// presence hosts only for a user whose record says Live (TU3 sub_82536BF8 `bl sub_8227D110`
// 0x82536CFC, else CLivePresence::Error 5; disc sub_826DE998 `lbz` +0 0x826DE9F0), and its update
// starts it again from error 5 once the record of the started user (TU3 dword_832DF7BC / disc
// dword_8329ED38) says Live (TU3 sub_82251460 0x82251498..0x82251528, disc sub_822521C8
// 0x822521F8..0x82252254).
//
// THE GUEST'S SYSTEM MESSAGE BOX IS THE SHELL'S TO SHOW. NO AUTO-ANSWER: Fable 3's sign-in warning (TU3
// sub_8236C588 / disc sub_82365898, keys GUI_SIGNIN_WARNING_TITLE / _BODY, buttons SIGNIN, CONTINUE,
// CANCEL, focus 0) spins on the sign-in manager's XN_SYS_UI byte: `cmplwi r3,0x3E5`, then
// `lbz r11,0x18(r25)` until set and until clear again (TU3 0x8236C90C..0x8236C950, disc
// 0x82365C1C..0x82365C64), and only then reads the button (disc `lwz r11,0x110+var_90(r1)`
// 0x82365C68): 1 CONTINUE joins the pad's player without a profile, 2 CANCEL drops the join, 0 SIGN IN
// (and an untouched -1) shows the sign-in UI again. The focused button is SIGN IN there, so taking it
// unasked looped between the two for good.

namespace {

/// How long a signed-in user's pad stays disconnected before the user is signed out: longer than a
/// wireless pad's reconnect, so a blip signs nobody out.
constexpr std::chrono::milliseconds kSignOutAfter{3000};

/// Per user 1..3: when its pad was first seen disconnected while signed in, in ms (0: connected).
std::atomic<int64_t> g_pad_gone_since[rex::xam::ILocalUsers::kMaxUsers]{};

/// The user the title's ask on this thread names (RefiiXamSigninAskFor), -1 none.
thread_local int32_t t_signin_for = -1;

/// The guide's player pages as the shell knows them (RefiiNetPlayerPage).
enum PlayerPage : uint32_t { kPlayerPageInvite = 1, kPlayerPageSessions = 2, kPlayerPageParty = 3 };

class GuideHost final : public rex::xam::IGuideHost {
public:
    void OnMessageBox(const rex::xam::GuideMessageBox& box) override {
        std::lock_guard<std::mutex> lock(mutex_);
        boxes_.push_back(box);
    }

    bool OnPage(const rex::xam::GuidePageRequest& request) override {
        switch (request.page) {
            // Fable 2's logbook row (`sub_826D9620` case 150) asks the guide for it once the profile is
            // signed in; the logbook itself unfolds into the rows, so the request is only counted.
            case rex::xam::GuidePage::kAchievements:
                refii::achievement::RequestAchievementsUi(request.user_index);
                return true;
            // An orb's Interact (the orb box's first row) asks for the other player's card, which on the
            // console carried Join Game and Invite to Game. The guest never waits on it.
            case rex::xam::GuidePage::kGamerCard: {
                std::lock_guard<std::mutex> lock(mutex_);
                card_xuid_ = request.xuid;
                ++card_requests_;
                return true;
            }
            // Fable III's friends channel (TU3 0x829C0600 / disc 0x82977B78, A on its three rows) asks for
            // the invite picker (TU3 sub_8236BA78 / disc sub_82365190), the joinable sessions (TU3
            // sub_8313EC10 / disc sub_8310D100) and the party (TU3 sub_8313EBE8 / disc sub_8310D0D8),
            // ignores each answer and closes the box.
            case rex::xam::GuidePage::kGameInvite:
                return AskForPlayerPage(kPlayerPageInvite, request.user_index);
            case rex::xam::GuidePage::kCommunitySessions:
                return AskForPlayerPage(kPlayerPageSessions, request.user_index);
            case rex::xam::GuidePage::kParty:
                return AskForPlayerPage(kPlayerPageParty, request.user_index);
        }
        return false;
    }

    std::optional<uint32_t> OnSignin(const rex::xam::SigninRequest& request) override {
        const int32_t named = t_signin_for;
        if (named < 1) {
            return request.free_user;
        }
        if (named >= static_cast<int32_t>(rex::xam::ILocalUsers::kMaxUsers)) {
            return std::nullopt;
        }
        const uint32_t user = static_cast<uint32_t>(named);
        if ((request.connected_users & (1u << user)) == 0u) {
            REXLOG_WARN("Refii sign-in: the title asked for user {}, whose pad is not connected", user);
            return std::nullopt;
        }
        return user;
    }

    void Forget() {
        std::lock_guard<std::mutex> lock(mutex_);
        boxes_.clear();
        for (std::atomic<int64_t>& since : g_pad_gone_since) {
            since.store(0);
        }
    }

    std::string FrontRecord() {
        std::lock_guard<std::mutex> lock(mutex_);
        if (boxes_.empty()) {
            return {};
        }
        const rex::xam::GuideMessageBox& box = boxes_.front();
        constexpr char kSep = '\x1F';
        std::string record = std::to_string(box.id) + kSep + std::to_string(box.user_index) + kSep +
                             std::to_string(box.flags) + kSep + std::to_string(box.focused_button) + kSep +
                             std::to_string(box.buttons.size()) + kSep + box.title + kSep + box.text;
        for (const std::string& caption : box.buttons) {
            record += kSep;
            record += caption;
        }
        return record;
    }

    /// Takes box `id` off the queue when `button` (-1: cancel) is an answer to it.
    bool Take(uint32_t id, int32_t button) {
        std::lock_guard<std::mutex> lock(mutex_);
        const auto found = std::find_if(boxes_.begin(), boxes_.end(),
                                        [id](const rex::xam::GuideMessageBox& box) { return box.id == id; });
        if (found == boxes_.end() || button < -1 || button >= static_cast<int32_t>(found->buttons.size())) {
            return false;
        }
        boxes_.erase(found);
        return true;
    }

    uint32_t CardRequest(uint64_t* xuid) {
        std::lock_guard<std::mutex> lock(mutex_);
        if (xuid != nullptr) {
            *xuid = card_xuid_;
        }
        return card_requests_;
    }

    uint32_t PageRequest(uint32_t* kind, uint32_t* user) {
        std::lock_guard<std::mutex> lock(mutex_);
        if (kind != nullptr) {
            *kind = page_;
        }
        if (user != nullptr) {
            *user = page_user_;
        }
        return page_requests_;
    }

private:
    bool AskForPlayerPage(PlayerPage page, uint32_t user) {
        std::lock_guard<std::mutex> lock(mutex_);
        page_ = page;
        page_user_ = user & 0xFFu;
        ++page_requests_;
        return true;
    }

    std::mutex mutex_;
    std::deque<rex::xam::GuideMessageBox> boxes_;
    uint64_t card_xuid_ = 0u;
    uint32_t card_requests_ = 0u;
    uint32_t page_ = 0u;
    uint32_t page_user_ = 0u;
    uint32_t page_requests_ = 0u;
};

GuideHost g_guide_host;

/// `user`'s pad is not connected this frame (RefiiXamNotePad).
void NoteMissingPad(rex::xam::ILocalUsers& users, uint32_t user) {
    if (!users.IsSignedIn(user) || users.GetOnlineUser() == user) {
        g_pad_gone_since[user].store(0);
        return;
    }
    const int64_t now = std::chrono::duration_cast<std::chrono::milliseconds>(
                            std::chrono::steady_clock::now().time_since_epoch())
                            .count();
    const int64_t since = g_pad_gone_since[user].load();
    if (since == 0) {
        g_pad_gone_since[user].store(now);
        return;
    }
    if (now - since < kSignOutAfter.count()) {
        return;
    }
    g_pad_gone_since[user].store(0);
    if (users.SignOut(user)) {
        REXLOG_INFO("Refii sign-in: user {}'s pad has been disconnected for {} ms, so the user is signed out", user,
                    kSignOutAfter.count());
    }
}

}  // namespace

std::shared_mutex& refii::RunningTitleMutex() {
    static std::shared_mutex mutex;
    return mutex;
}

rex::kernel::TitleRuntime*& refii::RunningTitleSlot() {
    static rex::kernel::TitleRuntime* title = nullptr;
    return title;
}

rex::xam::IGuideHost& refii::GuideHostForLaunch() {
    g_guide_host.Forget();
    return g_guide_host;
}

/// The title's hooks name the user their ask on this thread is for, and -1 after it.
extern "C" void RefiiXamSigninAskFor(int32_t user) {
    t_signin_for = user;
}

/// The title's hooks name the user its START accept takes the game for (Fable 3 rex_Splash_Accept /
/// rex_Splash_Input): the profile's Live sign-in becomes theirs (head note).
extern "C" void RefiiXamPlayerOneUser(uint32_t user) {
    refii::WithRunningTitle(
        [user](rex::kernel::TitleRuntime& title) { title.GetLocalUsers().SetOnlineUser(user); });
}

/// The shell's pad publication (RefiiHostSetControllerState, every frame per pad): a user signed in here
/// whose pad stays disconnected for kSignOutAfter is signed out (head note).
extern "C" void RefiiXamNotePad(uint32_t user, int32_t connected) {
    if (user < 1u || user >= rex::xam::ILocalUsers::kMaxUsers) {
        return;
    }
    if (connected != 0) {
        g_pad_gone_since[user].store(0);
        return;
    }
    refii::WithRunningTitle([user](rex::kernel::TitleRuntime& title) { NoteMissingPad(title.GetLocalUsers(), user); });
}

/// The oldest message box the guest is waiting on, as one record of fields split by 0x1F: id,
/// user, flags, the focused button, the button count, title, text, then each button's caption
/// (UTF-8, as the guest passed them). Returns the record's length, 0 when no box waits; the record
/// is cut at `capacity - 1` and NUL-terminated.
extern "C" uint32_t RefiiSystemMessageBoxFront(char* out, uint32_t capacity) {
    const std::string record = g_guide_host.FrontRecord();
    if (record.empty() || out == nullptr || capacity == 0u) {
        return static_cast<uint32_t>(record.size());
    }
    const size_t written = std::min<size_t>(record.size(), capacity - 1u);
    std::memcpy(out, record.data(), written);
    out[written] = '\0';
    return static_cast<uint32_t>(written);
}

/// The host's answer to box `id`: a button's index, or -1 to cancel it. Returns 0 for no such box or a
/// button the box does not have.
extern "C" int RefiiSystemMessageBoxAnswer(uint32_t id, int32_t button) {
    const std::optional<uint32_t> pressed =
        button >= 0 ? std::optional<uint32_t>(static_cast<uint32_t>(button)) : std::nullopt;
    bool answered = false;
    refii::WithRunningTitle([&](rex::kernel::TitleRuntime& title) {
        answered = g_guide_host.Take(id, button) && title.GetGuide().AnswerMessageBox(id, pressed);
    });
    return answered ? 1 : 0;
}

/// How many gamer cards the guest has asked for this run, and the XUID of the latest. The host
/// keeps the count it last answered and acts on a larger one.
extern "C" uint32_t RefiiGamerCardRequest(uint64_t* xuid) {
    return g_guide_host.CardRequest(xuid);
}

/// How many guide player pages the guest has asked for this run, and the latest one: `kind` 1 the
/// game-invite picker, 2 the joinable sessions, 3 the party; `user` the user index it passed. The host
/// keeps the count it last answered and acts on a larger one.
extern "C" uint32_t RefiiPlayerPageRequest(uint32_t* kind, uint32_t* user) {
    return g_guide_host.PageRequest(kind, user);
}
