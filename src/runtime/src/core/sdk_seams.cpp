// What our own SDK's XAM answered to the libraries above it, and ReXGlue 0.16's does not.
//
// Each of these was defined by a source file of ours that replaced one of the SDK's (xam_net.cpp,
// content_manager.cpp). The ones about saves ask the content manager of our SDK branch; what the
// guest asks the guide for is in guide_host.cpp, and our own traffic in coop_transport.cpp.
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <string>
#include <string_view>

#include <rex/string/text.h>
#include <rex/xam/content_manager.h>

#include "core/rex_log.h"
#include "core/running_title.h"
#include "core/title_access.h"

namespace {

/// The saves this thread's listings leave out. A title's own list is what the enumeration hands it
/// (Fable 2's co-op picker pushes each entry straight into its vectors), so a save the host must keep
/// off one list is left out there, for the listings made on the thread that asked and only until it
/// says so. User content only.
struct Omission {
    std::string name;
    /// THE COUCH PARTNER'S SAVES. One shared save set holds both couch players' saves; the 360 kept
    /// the partner's on the partner's profile, where player one's own continue never listed them. A
    /// save the partner's hero was last written into carries `"partner_save": true` in Refii's sidecar
    /// beside it (refii_save.json, Godot/src/Engine/save/Engine_SaveSidecar.cs).
    bool partner_saves = false;
};

thread_local Omission t_omission;

bool IsPartnerSave(const std::filesystem::path& package) {
    std::ifstream file(package / "refii_save.json", std::ios::binary);
    if (!file) {
        return false;
    }
    const std::string text((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
    static constexpr std::string_view kKey = "\"partner_save\"";
    static constexpr const char* kBlanks = " \t\r\n";
    size_t at = text.find(kKey);
    if (at == std::string::npos) {
        return false;
    }
    at = text.find_first_not_of(kBlanks, at + kKey.size());
    if (at == std::string::npos || text[at] != ':') {
        return false;
    }
    at = text.find_first_not_of(kBlanks, at + 1);
    return at != std::string::npos && text.compare(at, 4, "true") == 0;
}

void ApplyOmission() {
    rex::kernel::TitleRuntime* const title = refii::LoadedTitle();
    if (title == nullptr) {
        return;
    }
    if (t_omission.name.empty() && !t_omission.partner_saves) {
        title->GetContentManager().SetListingFilter({});
        return;
    }
    title->GetContentManager().SetListingFilter([omit = t_omission](const std::filesystem::path& package) {
        return (!omit.name.empty() && rex::string::PathToUTF8(package.filename()) == omit.name) ||
               (omit.partner_saves && IsPartnerSave(package));
    });
}

}  // namespace

/// The save named `file_name` is left out of every listing this thread makes until this is called
/// again with null or "".
extern "C" void RefiiContentListingOmit(const char* file_name) {
    t_omission.name = file_name != nullptr ? file_name : "";
    ApplyOmission();
}

/// While `on`, every save the couch partner's hero was last written into is left out of the listings
/// this thread makes.
extern "C" void RefiiContentListingOmitPartnerSaves(int32_t on) {
    t_omission.partner_saves = on != 0;
    ApplyOmission();
}

/// 1 when the disk refused a save (the last good state stays) since this was last asked. The titles'
/// save writers ask before and after.
extern "C" int32_t RefiiContentTakeSaveFailure() {
    bool refused = false;
    refii::WithRunningTitle(
        [&](rex::kernel::TitleRuntime& title) { refused = title.GetContentManager().TakeWriteFailure(); });
    return refused ? 1 : 0;
}

/// 1 while a save is part-written, so that a quit can let it finish (src/hostcore/src/lifecycle.cpp).
extern "C" int32_t RefiiContentWriteInProgress() {
    bool writing = false;
    refii::WithRunningTitle(
        [&](rex::kernel::TitleRuntime& title) { writing = title.GetContentManager().IsWritingContent(); });
    return writing ? 1 : 0;
}
