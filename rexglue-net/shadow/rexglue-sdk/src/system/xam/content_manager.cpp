/**
 ******************************************************************************
 * Xenia : Xbox 360 Emulator Research Project                                 *
 ******************************************************************************
 * Copyright 2020 Ben Vanik. All rights reserved.                             *
 * Released under the BSD license - see LICENSE in the root for more details. *
 ******************************************************************************
 *
 * @modified    Tom Clay, 2026 - Adapted for ReXGlue runtime
 */

#include <algorithm>
#include <array>
#include <atomic>
#include <cerrno>
#include <chrono>
#include <cstddef>
#include <cstring>
#include <cstdlib>
#include <fstream>
#include <future>
#include <iterator>
#include <map>
#include <mutex>
#include <optional>
#include <queue>
#include <set>
#include <string>
#include <string_view>
#include <thread>
#include <unordered_map>
#include <utility>
#include <vector>

#include <fcntl.h>
#if defined(_WIN32)
#include <io.h>
#else
#include <unistd.h>
#endif

#include <fmt/format.h>

#include <rex/cvar.h>
#include <rex/filesystem.h>
#include <rex/filesystem/devices/host_path_device.h>
#include <rex/filesystem/devices/stfs_container_device.h>
#include <rex/platform.h>
#include <rex/string.h>
#include <rex/system/kernel_state.h>
#include <rex/system/xam/content_device.h>
#include <rex/system/xam/content_manager.h>
#include <rex/system/xfile.h>
#include <rex/system/xobject.h>

REXCVAR_DEFINE_STRING(content_title_folders, "", "Runtime",
                      "Each title's content folder in the profile, as TITLEID=Folder pairs separated "
                      "by ';'. A title not named uses its id.");

REXCVAR_DEFINE_STRING(dlc_data_root, "", "Runtime",
                      "Host directory holding extracted Marketplace DLC packages for the running title.");

namespace rex {
namespace system {
namespace xam {

static const char* kThumbnailFileName = "__thumbnail.png";

static const char* kGameUserContentDirName = "profile";

static const char* kGameContentHeaderDirName = "Headers";

static int content_device_id_ = 0;

// REFII SHADOW: A PACKAGE IS WRITTEN WHOLE OR NOT AT ALL. The guest opens a save package, writes
// its files in place and closes it (Fable 2: lhSaveManager_WritePackage, WriteHeroPackage and
// SaveGame_LoadFromDevice all end in XamContentClose, TU1 sub_82449BD8). A process that dies
// between the two - a guest exit(1) part-way through a write, a crash, power loss - or a write the
// host refuses (a full disk, a file it may not replace) must not cost the save that was there:
//  - before the first change to an open package it is copied aside (HostPathDevice::PrepareWrite);
//    a package that cannot be copied is not changed at all, the guest's open for writing fails;
//  - the close drops the copy only if every write went through and is on the disk; else the copy
//    is put back, and stays for the next open if even that fails;
//  - a copy still there at the next open means the last session never closed the package: it is put
//    back before the guest sees it. A package created in that open had no earlier state: it is
//    removed.
// The copies live beside the content types, <title folder>/refii-pending/<type>/<name>, where no
// listing looks. A copy is made as .<name>.partial, gets the whole marker as its last file and only
// then its name; it is taken away as .<name>.done, and the package it replaces waits as
// .<name>.replaced. A copy without the marker is from an older build and may be half a copy: it never
// replaces a save that is more complete (JudgeCopy), and what it replaces, or it itself, is kept
// as .<name>.kept-<n>. A deleted package goes by way of .<name>.done too (RemovePackage).
// A write the disk refused is also reported: the close fails, and RefiiContentTakeSaveFailure tells the
// titles' save writers, which tell the player.
static const char* kPendingDirName = "refii-pending";
static const char* kCreatedMarkerName = ".refii-created";
static const char* kDoneMarkerName = ".refii-done";
static const char* kWholeMarkerName = ".refii-whole";
static constexpr std::string_view kIncomingSuffix = ".refii-incoming";

// Layout verified at compile time with clang: XCONTENT_DATA (0x134) + 4B align pad,
// xuid @ 0x138, title_id @ 0x140, trailing 4B pad -> sizeof(XCONTENT_AGGREGATE_DATA) == 0x148.
static_assert(sizeof(XCONTENT_AGGREGATE_DATA) == 0x148);

// REFII SHADOW: ONE PACKAGE LEFT OUT OF THE LISTINGS ON THIS THREAD. A title's own list is what the
// enumeration hands it (Fable 2's co-op picker pushes each entry straight into its vectors), so a
// package the host must keep off one list is left out here, for the listings made on the thread that
// set it and only until it is cleared (RefiiContentListingOmit). User content only: the device's
// marketplace listing is never touched.
static thread_local std::string t_listing_omit;

// REFII SHADOW: THE COUCH PARTNER'S SAVES LEFT OUT OF THE LISTINGS ON THIS THREAD. One shared save set holds
// both couch players' saves; the 360 kept the partner's on the partner's profile, where player one's own
// continue never listed them. A save the partner's hero was last written into carries `"partner_save": true`
// in Refii's sidecar beside it (refii_save.json, Godot/src/Engine/save/Engine_SaveSidecar.cs); while a title's
// own pick for player one lists saves (RefiiContentListingOmitPartnerSaves: Fable 3's continue walks), such
// saves are left out. User content only.
static thread_local bool t_omit_partner_saves = false;

static bool IsPartnerSave(const std::filesystem::path& package_path) {
  std::ifstream file(package_path / "refii_save.json", std::ios::binary);
  if (!file) {
    return false;
  }
  const std::string text((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
  static constexpr std::string_view kKey = "\"partner_save\"";
  const size_t key = text.find(kKey);
  if (key == std::string::npos) {
    return false;
  }
  size_t at = key + kKey.size();
  const auto blanks = [&] {
    while (at < text.size() && (text[at] == ' ' || text[at] == '\t' || text[at] == '\r' || text[at] == '\n')) {
      ++at;
    }
  };
  blanks();
  if (at >= text.size() || text[at] != ':') {
    return false;
  }
  ++at;
  blanks();
  return text.compare(at, 4, "true") == 0;
}

static std::filesystem::path PendingPath(const std::filesystem::path& package_path) {
  const auto type_dir = package_path.parent_path();
  return type_dir.parent_path() / kPendingDirName / type_dir.filename() / package_path.filename();
}

static std::filesystem::path PendingSibling(const std::filesystem::path& pending,
                                            std::string_view suffix) {
  return pending.parent_path() / rex::to_path("." + rex::path_to_utf8(pending.filename()) +
                                              std::string(suffix));
}

// One thread at a time moves packages and copies around. Nothing below takes another lock.
static std::recursive_mutex g_pending_mutex;

// A disk that cannot flush at all says so in other words (EINVAL): that is no lost write.
static bool FlushLostData() {
#if REX_PLATFORM_WIN32
  return errno == EIO || errno == ENOSPC;
#else
  return errno == EIO || errno == ENOSPC || errno == EDQUOT;
#endif
}

// Puts what was written to `path` on the disk. False only when the disk refused data it had accepted
// before; a file that cannot be opened for this has none of ours waiting, unless `ours`.
static bool SyncPath(const std::filesystem::path& path, bool ours = false) {
#if REX_PLATFORM_WIN32
  const int file = _wopen(path.c_str(), _O_RDWR | _O_BINARY);  // a folder does not open: nothing to do
  if (file < 0) {
    return !ours;
  }
  const bool synced = _commit(file) == 0 || !FlushLostData();
  _close(file);
#else
  const int file = open(path.c_str(), O_RDONLY | O_CLOEXEC);
  if (file < 0) {
    return !ours;
  }
  const bool synced = fsync(file) == 0 || !FlushLostData();
  close(file);
#endif
  return synced;
}

// Several files at once: a journal takes them in one turn of the disk, and a game thread waits for this.
static bool SyncFiles(const std::vector<std::filesystem::path>& files, bool ours) {
  std::vector<std::future<bool>> others;
  for (size_t i = 1; i < files.size(); ++i) {
    others.push_back(std::async(std::launch::async | std::launch::deferred,
                                [&files, i, ours] { return SyncPath(files[i], ours); }));
  }
  bool synced = files.empty() || SyncPath(files.front(), ours);
  for (auto& other : others) {
    synced = other.get() && synced;
  }
  return synced;
}

// A rename the host may refuse for a moment (Windows: a virus scanner or cloud sync holds a file).
static bool RenamePatiently(const std::filesystem::path& from, const std::filesystem::path& to,
                            std::error_code& ec) {
  for (int attempt = 0;; ++attempt) {
    std::filesystem::rename(from, to, ec);
    if (!ec) {
      return true;
    }
    if (!REX_PLATFORM_WIN32 || attempt == 10 || ec == std::errc::cross_device_link) {
      return false;
    }
    std::this_thread::sleep_for(std::chrono::milliseconds(20));
  }
}

static bool RenamePatiently(const std::filesystem::path& from, const std::filesystem::path& to) {
  std::error_code ec;
  return RenamePatiently(from, to, ec);
}

// Whether a rename was refused because the two folders are on two disks (one of them is a link).
static bool OnTwoDisks(const std::filesystem::path& from, const std::filesystem::path& to,
                       const std::error_code& refused) {
  if (refused == std::errc::cross_device_link) {
    return true;
  }
#if REX_PLATFORM_WIN32
  // Windows says "access denied" for a folder.
  std::error_code ec_from, ec_to;
  const auto real_from = std::filesystem::canonical(from.parent_path(), ec_from);
  const auto real_to = std::filesystem::canonical(to.parent_path(), ec_to);
  return !ec_from && !ec_to && real_from.root_name() != real_to.root_name();
#else
  return false;
#endif
}

// Copies one file. Plain reads and writes only: a disk that refuses rights,
// times or attributes (std::filesystem::copy gives up there) still takes the contents.
static bool CopyFileOver(const std::filesystem::path& from, const std::filesystem::path& to,
                         std::error_code& ec) {
  errno = 0;
  FILE* in = rex::filesystem::OpenFile(from, "rb");
  FILE* out = in ? rex::filesystem::OpenFile(to, "wb") : nullptr;
  bool copied = out != nullptr;
  std::vector<char> part(256 * 1024);
  while (copied) {
    const size_t count = fread(part.data(), 1, part.size(), in);
    if (count == 0) {
      copied = !ferror(in);
      break;
    }
    copied = fwrite(part.data(), 1, count, out) == count;
  }
  copied = copied && fflush(out) == 0;
  const int error = errno;
  if (in) {
    fclose(in);
  }
  if (out && fclose(out) != 0) {
    copied = false;
  }
  if (!copied) {
    ec = std::error_code(error ? error : EIO, std::generic_category());
  }
  return copied;
}

static void CopyTreeOnce(const std::filesystem::path& from, const std::filesystem::path& to,
                         std::error_code& ec) {
  std::error_code ignored;
  std::filesystem::remove_all(to, ignored);
  std::filesystem::create_directories(to, ec);
  if (ec) {
    return;
  }
  std::vector<std::filesystem::path> made_files, made_folders;
  std::filesystem::recursive_directory_iterator it(from, ec), end;
  while (!ec && it != end) {
    const auto target = to / it->path().lexically_relative(from);
    if (it->is_directory(ignored)) {
      std::filesystem::create_directories(target, ec);
      made_folders.push_back(target);
    } else if (it->path().filename() != kWholeMarkerName) {
      CopyFileOver(it->path(), target, ec);
      made_files.push_back(target);
    }
    if (!ec) {
      it.increment(ec);
    }
  }
  // Flushed only now: a copy that has to start again costs no flush.
  if (!ec && !SyncFiles(made_files, /*ours=*/true)) {
    ec = std::make_error_code(std::errc::io_error);
  }
  for (const auto& folder : made_folders) {
    if (!ec && !SyncPath(folder)) {
      ec = std::make_error_code(std::errc::io_error);
    }
  }
}

// Copies a package's files into the new folder `to`. They are on the disk when this returns; `to` itself
// is the caller's to flush, once it is complete. A file that goes away between the listing and the copy
// (the host's own sidecar is written as .tmp and renamed) makes the copy start again.
static bool CopyTree(const std::filesystem::path& from, const std::filesystem::path& to,
                     std::error_code& ec) {
  for (int attempt = 0; attempt < 20; ++attempt) {
    ec.clear();
    CopyTreeOnce(from, to, ec);
    if (ec != std::errc::no_such_file_or_directory) {
      break;
    }
  }
  return !ec;
}

static bool MakeMarker(const std::filesystem::path& path) {
  FILE* marker = rex::filesystem::OpenFile(path, "wb");
  return marker && fclose(marker) == 0;
}

static std::set<std::filesystem::path> FilesBelow(const std::filesystem::path& root,
                                                  std::error_code& ec) {
  std::set<std::filesystem::path> files;
  for (std::filesystem::recursive_directory_iterator it(root, ec), end; !ec && it != end;
       it.increment(ec)) {
    std::error_code type_ec;
    if (!it->is_directory(type_ec) && it->path().filename() != kWholeMarkerName) {
      files.insert(it->path().lexically_relative(root));
    }
  }
  return files;
}

// How the copy's file stands to the package's: the same, the package's cut short, or anything else.
enum class Compared { kSame, kCopyIsCutShort, kPackageIsShorter, kDifferent };

static Compared CompareFiles(const std::filesystem::path& copy, const std::filesystem::path& package) {
  std::ifstream file_a(copy, std::ios::binary), file_b(package, std::ios::binary);
  if (!file_a || !file_b) {
    return Compared::kDifferent;
  }
  const std::istreambuf_iterator<char> end;
  std::istreambuf_iterator<char> a(file_a), b(file_b);
  while (a != end && b != end && *a == *b) {
    ++a;
    ++b;
  }
  if (a == end) {
    return b == end ? Compared::kSame : Compared::kCopyIsCutShort;
  }
  std::error_code ec_a, ec_b;
  const auto size_a = std::filesystem::file_size(copy, ec_a);
  const auto size_b = std::filesystem::file_size(package, ec_b);
  return !ec_a && !ec_b && size_b < size_a ? Compared::kPackageIsShorter : Compared::kDifferent;
}

// What a copy is worth beside the package, which matters when it has no whole marker: Refii's builds before
// the marker made and removed their copy in place, so a session that ended then left half of one beside a
// good save.
enum class CopyWorth { kSame, kBetter, kDoubtful };

static CopyWorth JudgeCopy(const std::filesystem::path& pending,
                                   const std::filesystem::path& package_path) {
  std::error_code ec_copy, ec_package;
  const auto copy = FilesBelow(pending, ec_copy);
  const auto package = FilesBelow(package_path, ec_package);
  if (ec_copy || ec_package || !std::includes(copy.begin(), copy.end(), package.begin(), package.end())) {
    return CopyWorth::kDoubtful;  // The save has a file the copy lacks.
  }
  bool same = copy.size() == package.size();
  bool better = !same;  // The save lacks a file the copy has.
  for (const auto& name : package) {
    switch (CompareFiles(pending / name, package_path / name)) {
      case Compared::kSame:
        continue;
      case Compared::kCopyIsCutShort:
        return CopyWorth::kDoubtful;
      case Compared::kPackageIsShorter:
        better = true;
        [[fallthrough]];
      case Compared::kDifferent:
        same = false;
        break;
    }
  }
  return same ? CopyWorth::kSame : better ? CopyWorth::kBetter : CopyWorth::kDoubtful;
}

// The packages of this session that are part-written: from the first change to the end of the close.
struct BeingWritten {
  bool created = false;
  // Size and time of each file before the first change: what still has both was not written.
  std::map<std::filesystem::path, std::pair<uintmax_t, std::filesystem::file_time_type>> before;
};
static std::mutex g_being_written_mutex;
static std::map<std::filesystem::path, BeingWritten> g_being_written;

static void SetBeingWritten(const std::filesystem::path& package_path, BeingWritten state) {
  std::lock_guard<std::mutex> lock(g_being_written_mutex);
  g_being_written[package_path] = std::move(state);
}

static std::optional<BeingWritten> GetBeingWritten(const std::filesystem::path& package_path) {
  std::lock_guard<std::mutex> lock(g_being_written_mutex);
  const auto it = g_being_written.find(package_path);
  return it == g_being_written.end() ? std::nullopt : std::optional(it->second);
}

static void NotBeingWritten(const std::filesystem::path& package_path) {
  std::lock_guard<std::mutex> lock(g_being_written_mutex);
  g_being_written.erase(package_path);
}

// A save the disk refused since the title's writer last asked (RefiiContentTakeSaveFailure).
static std::atomic<int32_t> g_save_failed{0};

static bool FileState(const std::filesystem::path& path, uintmax_t& size,
                      std::filesystem::file_time_type& time) {
  std::error_code size_ec, time_ec;
  size = std::filesystem::file_size(path, size_ec);
  time = std::filesystem::last_write_time(path, time_ec);
  return !size_ec && !time_ec;
}

// Puts the package's written files on the disk.
static bool SyncPackage(const std::filesystem::path& package_path, const BeingWritten& state) {
  std::vector<std::filesystem::path> written;
  std::error_code ec;
  for (std::filesystem::recursive_directory_iterator it(package_path, ec), end; !ec && it != end;
       it.increment(ec)) {
    const auto known = state.before.find(it->path().lexically_relative(package_path));
    uintmax_t size = 0;
    std::filesystem::file_time_type time;
    if (known != state.before.end() && FileState(it->path(), size, time) &&
        known->second == std::pair(size, time)) {
      continue;
    }
    written.push_back(it->path());
  }
  const bool synced = SyncFiles(written, /*ours=*/false) && SyncPath(package_path);
  if (state.created) {
    SyncPath(package_path.parent_path());  // Its name is new there.
  }
  return synced;
}

// Something that may be the only good state of a save, kept where nothing reads or deletes it.
static bool KeepAside(const std::filesystem::path& what, const std::filesystem::path& package_path,
                      const char* why) {
  std::error_code ec;
  const auto pending = PendingPath(package_path);
  for (int number = 1; number < 1000; ++number) {
    const auto kept = PendingSibling(pending, fmt::format(".kept-{}", number));
    if (std::filesystem::exists(kept, ec)) {
      continue;
    }
    bool moved = RenamePatiently(what, kept, ec);
    if (!moved && OnTwoDisks(what, kept, ec)) {
      const auto partial = PendingSibling(pending, ".partial");
      moved = CopyTree(what, partial, ec) && RenamePatiently(partial, kept, ec);
      if (moved) {
        std::filesystem::remove_all(what, ec);
      }
    }
    if (moved) {
      REXSYS_WARN("Content package {}: {}; it is kept in {}", rex::path_to_utf8(package_path), why,
                  rex::path_to_utf8(kept));
      return true;
    }
    break;
  }
  REXSYS_ERROR("Content package {}: {}, and {} could not be moved aside ({})",
               rex::path_to_utf8(package_path), why, rex::path_to_utf8(what), ec.message());
  return false;
}

// Makes the name `.done` free. What cannot be deleted there would block every later save of that name.
static std::filesystem::path FreeDone(const std::filesystem::path& package_path) {
  std::error_code ec;
  const auto done = PendingSibling(PendingPath(package_path), ".done");
  std::filesystem::remove_all(done, ec);
  if (std::filesystem::exists(done, ec)) {
    KeepAside(done, package_path, "something deleted before could not be removed");
  }
  return done;
}

// The copy is no longer wanted. It goes under another name first, so that a session that ends while it
// is being deleted never leaves half a copy to be put back. False when it is still there and will
// be put back.
static bool EndPending(const std::filesystem::path& package_path) {
  std::error_code ec;
  const auto pending = PendingPath(package_path);
  if (!std::filesystem::exists(pending, ec)) {
    return true;
  }
  const auto done = FreeDone(package_path);
  if (RenamePatiently(pending, done)) {
    SyncPath(pending.parent_path());
    std::filesystem::remove_all(done, ec);
    return true;
  }
  if (MakeMarker(pending / kDoneMarkerName)) {
    return true;  // RestorePending takes it for done.
  }
  REXSYS_ERROR("Content package {}: the copy of its last state at {} could not be removed and will be "
               "put back at the next open",
               rex::path_to_utf8(package_path), rex::path_to_utf8(pending));
  return false;
}

// Puts the copy in the package's place. Both are whole folders: two renames need no room on a full
// disk. A session that ends between them leaves `.replaced` and no package; ListContent finishes the job.
static bool SwapIn(const std::filesystem::path& pending, const std::filesystem::path& package_path,
                   bool whole, std::error_code& ec) {
  const auto replaced = PendingSibling(pending, ".replaced");
  std::error_code ignored;
  const bool had_package = std::filesystem::exists(package_path, ignored);
  if (had_package) {
    std::filesystem::remove_all(replaced, ignored);
  }
  if (!had_package || RenamePatiently(package_path, replaced, ec)) {
    if (RenamePatiently(pending, package_path, ec)) {
      SyncPath(package_path.parent_path());
      std::filesystem::remove(package_path / kWholeMarkerName, ignored);
      if (whole || !std::filesystem::exists(replaced, ignored)) {
        std::filesystem::remove_all(replaced, ignored);
      } else {
        KeepAside(replaced, package_path, "the state that was replaced");
      }
      return true;
    }
    if (had_package) {
      RenamePatiently(replaced, package_path);
    }
  }
  if (!OnTwoDisks(pending, package_path, ec)) {
    return false;
  }
  // The type folder is on another disk (a link): the copy is copied there, then renamed there. The copy
  // itself stays until that is done, and an empty `.replaced` tells ListContent that it is not done.
  const auto incoming = package_path.parent_path() /
                        rex::to_path("." + rex::path_to_utf8(package_path.filename()) +
                                     std::string(kIncomingSuffix));
  if (!CopyTree(pending, incoming, ec) || !SyncPath(incoming)) {
    std::filesystem::remove_all(incoming, ignored);
    return false;
  }
  std::filesystem::create_directories(replaced, ec);
  if (ec || (had_package && !whole &&
             !KeepAside(package_path, package_path, "the state that was replaced"))) {
    std::filesystem::remove_all(incoming, ignored);
    return false;
  }
  SyncPath(pending.parent_path());
  std::filesystem::remove_all(package_path, ec);
  if (ec || !RenamePatiently(incoming, package_path, ec)) {
    return false;  // The copy still waits.
  }
  SyncPath(package_path.parent_path());
  EndPending(package_path);
  std::filesystem::remove_all(replaced, ignored);
  return true;
}

// Puts the copy back, if there is one. False when it could not be: the copy is still there then.
static bool RestorePending(const std::filesystem::path& package_path, const char* why) {
  std::lock_guard<std::recursive_mutex> lock(g_pending_mutex);
  std::error_code ec;
  const auto pending = PendingPath(package_path);
  if (!std::filesystem::exists(pending, ec)) {
    return true;
  }
  if (std::filesystem::exists(pending / kDoneMarkerName, ec)) {
    return RenamePatiently(pending, FreeDone(package_path));
  }
  if (std::filesystem::exists(pending / kCreatedMarkerName, ec)) {
    std::filesystem::remove_all(package_path, ec);
    if (std::filesystem::exists(package_path, ec)) {
      REXSYS_ERROR("Content package {} was created but {}, and could not be removed",
                   rex::path_to_utf8(package_path), why);
      return false;
    }
    EndPending(package_path);
    REXSYS_WARN("Content package {} was created but {}: removed", rex::path_to_utf8(package_path),
                why);
    return true;
  }
  const bool whole = std::filesystem::exists(pending / kWholeMarkerName, ec);
  if (!whole) {
    const auto files = FilesBelow(pending, ec);
    if (!ec && files.empty()) {
      EndPending(package_path);  // Nothing was copied yet.
      return true;
    }
  }
  if (std::filesystem::exists(package_path, ec)) {
    const auto worth = JudgeCopy(pending, package_path);
    if (worth == CopyWorth::kSame) {
      EndPending(package_path);
      return true;
    }
    if (!whole && worth == CopyWorth::kDoubtful) {
      KeepAside(pending, package_path, "an old copy of it may be only half a copy, so the save stays as it is");
      return true;
    }
  }
  if (!SwapIn(pending, package_path, whole, ec)) {
    REXSYS_ERROR("Content package {}: {}, and its last state could not be put back ({}); it is kept in {}",
                 rex::path_to_utf8(package_path), why, ec.message(), rex::path_to_utf8(pending));
    return false;
  }
  REXSYS_WARN("Content package {}: {}; put back to the state it opened in",
              rex::path_to_utf8(package_path), why);
  return true;
}

// Deletes a package and what waits for it. One rename takes it out of the listed folder under the name that
// owns nothing, so a session that ends part-way leaves the whole package or none. `.replaced` goes before it
// (without it no listing puts a copy back), the copy after it (until then it can still make a package whole).
// A rename the host refuses changes nothing. Only where the saves are on another disk are the files deleted
// in place; a session that ends in that can still leave half a package.
// A session that ends just before the rename leaves the old state listed, to be put back whole. One that
// ends after it can leave the copy: ListContent drops it while `.done` is there. Past that it stays until a
// new package gets the name; the guest cannot open it, XamContentCreate opens only a package that exists.
// True when there was a package; `ec` says whether it could not be deleted.
static bool RemovePackage(const std::filesystem::path& package_path, std::error_code& ec) {
  std::lock_guard<std::recursive_mutex> lock(g_pending_mutex);
  std::error_code ignored;
  const auto pending = PendingPath(package_path);
  NotBeingWritten(package_path);
  std::filesystem::remove_all(PendingSibling(pending, ".replaced"), ignored);
  const bool had_package = std::filesystem::exists(package_path, ignored);
  if (had_package) {
    std::filesystem::create_directories(pending.parent_path(), ignored);
    const auto done = FreeDone(package_path);
    if (RenamePatiently(package_path, done, ec)) {
      SyncPath(pending.parent_path());
      SyncPath(package_path.parent_path());
      std::filesystem::remove_all(done, ignored);
    } else if (OnTwoDisks(package_path, done, ec)) {
      ec.clear();
      std::filesystem::remove_all(package_path, ec);
    }
    if (ec) {
      return true;
    }
  }
  EndPending(package_path);
  return had_package;
}

static constexpr const char* kLeftOpen = "the last session ended part-way through writing it";

static bool BeginPending(const std::filesystem::path& package_path, bool created) {
  std::lock_guard<std::recursive_mutex> lock(g_pending_mutex);
  std::error_code ec;
  const auto pending = PendingPath(package_path);
  const auto partial = PendingSibling(pending, ".partial");
  BeingWritten state;
  state.created = created;
  std::filesystem::remove_all(partial, ec);
  if (!created) {
    std::filesystem::remove_all(PendingSibling(pending, ".replaced"), ec);
    std::filesystem::remove(package_path / kWholeMarkerName, ec);
    for (const auto& name : FilesBelow(package_path, ec)) {
      auto& known = state.before[name];
      if (!FileState(package_path / name, known.first, known.second)) {
        state.before.erase(name);
      }
    }
  }
  ec.clear();
  std::filesystem::create_directories(created ? partial : pending.parent_path(), ec);
  // The marker goes in last: a folder that has it is a whole copy.
  const bool made = !ec && (created ? MakeMarker(partial / kCreatedMarkerName)
                                    : CopyTree(package_path, partial, ec) &&
                                          MakeMarker(partial / kWholeMarkerName)) &&
                    SyncPath(partial) && RenamePatiently(partial, pending, ec);
  if (!made) {
    REXSYS_ERROR("Content package {}: its last state could not be copied aside ({}); {}",
                 rex::path_to_utf8(package_path), ec ? ec.message() : "write error",
                 created ? "this new package is unprotected" : "nothing is written to it");
    std::filesystem::remove_all(partial, ec);
    if (!created) {
      g_save_failed = 1;
      return false;
    }
  } else {
    SyncPath(pending.parent_path());
  }
  SetBeingWritten(package_path, std::move(state));
  return made;
}

static rex::filesystem::HostPathDevice* PackageDevice(KernelState* kernel_state,
                                                      const std::string_view root_name) {
  auto* root = kernel_state->file_system()->ResolvePath(std::string(root_name) + ":");
  return root ? dynamic_cast<rex::filesystem::HostPathDevice*>(root->device()) : nullptr;
}

// The guest closed the package: its copy goes, unless a write failed. False when what the guest wrote
// is not in the package now.
static bool FinishPending(const std::filesystem::path& package_path, bool write_failed) {
  std::lock_guard<std::recursive_mutex> lock(g_pending_mutex);
  const auto state = GetBeingWritten(package_path);
  if (!state) {
    if (write_failed) {
      g_save_failed = 1;
    }
    return !write_failed;  // Nothing was written.
  }
  std::error_code ec;
  bool written = !write_failed && SyncPackage(package_path, *state);
  if (written) {
    if (!EndPending(package_path)) {
      written = false;  // The next open puts the old state back, so the player is told now.
      g_save_failed = 1;
    }
  } else {
    g_save_failed = 1;
    if (std::filesystem::exists(PendingPath(package_path), ec)) {
      RestorePending(package_path, "a write to it failed");
    } else if (state->created) {
      std::filesystem::remove_all(package_path, ec);  // It never had a whole state.
    } else {
      REXSYS_ERROR("Content package {}: a write to it failed, and the copy of its last state is gone",
                   rex::path_to_utf8(package_path));
    }
  }
  NotBeingWritten(package_path);
  return written;
}

ContentPackage::ContentPackage(KernelState* kernel_state, const std::string_view root_name,
                               const XCONTENT_AGGREGATE_DATA& data,
                               const std::filesystem::path& package_path, bool read_only)
    : kernel_state_(kernel_state), root_name_(root_name), package_path_(package_path), license_(0) {
  device_path_ = fmt::format("\\Device\\Content\\{0}\\", ++content_device_id_);
  content_data_ = data;

  auto fs = kernel_state_->file_system();
  auto device = std::make_unique<rex::filesystem::HostPathDevice>(device_path_, package_path, read_only,
                                                                  /*allow_share_delete=*/true);
  device->Initialize();
  fs->RegisterDevice(std::move(device));
  fs->RegisterSymbolicLink(root_name_ + ":", device_path_);
}

ContentPackage::~ContentPackage() {
  auto fs = kernel_state_->file_system();
  fs->UnregisterSymbolicLink(root_name_ + ":");

  // REFII SHADOW: THE GUEST OWNS ITS HANDLES. The pristine close force-released every file
  // handle still open inside the package (CloseOpenedFilesFromContent) so the device could be
  // torn down safely. That steals handle NUMBERS: the freed slots are recycled at once (the
  // next save open's event took one), and when the guest later closes its own, now stale,
  // file handle it closes the recycled object instead - the event a deferred completion has
  // to signal - and the GameThread waits forever in XGetOverlappedResult (2026-09-03, save
  // load in the world-session ctor, event F8000254). The device's entries are what an open
  // XFile points at, so the device stays registered while any of its files is open; the
  // symbolic link is gone, so nothing new can reach it.
  const auto open_files =
      kernel_state_->object_table()->GetObjectsByType<XFile>(XObject::Type::File);
  size_t still_open = 0;
  for (const object_ref<XFile>& file : open_files) {
    if (rex::string::utf8_starts_with(file->entry()->absolute_path(), device_path_)) {
      ++still_open;
    }
  }
  if (still_open) {
    REXSYS_WARN("Content package '{}' closed with {} file(s) still open - device {} kept alive "
                "for them; the guest closes its own handles",
                root_name_, still_open, device_path_);
    return;
  }
  fs->UnregisterDevice(device_path_);
}

void ContentPackage::LoadPackageLicenseMask(const std::filesystem::path header_path) {
  if (!std::filesystem::exists(header_path)) {
    return;
  }

  auto file = rex::filesystem::OpenFile(header_path, "rb");
  if (!file) {
    return;
  }

  auto file_size = std::filesystem::file_size(header_path);
  if (file_size < sizeof(XCONTENT_AGGREGATE_DATA) + sizeof(license_)) {
    fclose(file);
    return;
  }

  fseek(file, sizeof(XCONTENT_AGGREGATE_DATA), SEEK_SET);
  fread(&license_, 1, sizeof(license_), file);
  fclose(file);
}

// REFII SHADOW: THE ROOT IS ONE PROFILE. The host states user_data_root as the profile's own
// folder and names each title's folder in it (content_title_folders), so the layout is
//
//   content_root/<title folder>/<content type>/<file name>/
//   content_root/<title folder>/Headers/<content type>/<file name>.header
//   content_root/<title folder>/profile/<setting id>
//
// and the XUID picks no folder. The guest never reads a package's XUID back: enumeration hands
// it XCONTENT_DATA without one, and XamContentGetCreator answers the live profile (F2 TU1
// sub_82449930 -> XamContentGetCreator, F3 0x83100908 copies 0x134 bytes and the title id only).
// Marketplace content (type 2) is the device's, every other type the profile's: a listing for
// the common owner (xuid 0) sees only the first, one for the signed-in xuid only the rest, so
// the enumerators' two calls never list a package twice.
ContentManager::ContentManager(KernelState* kernel_state, const std::filesystem::path& root_path)
    : kernel_state_(kernel_state), root_path_(root_path) {
  const std::string folders = REXCVAR_GET(content_title_folders);
  for (size_t pos = 0; pos < folders.size();) {
    size_t end = folders.find(';', pos);
    if (end == std::string::npos) {
      end = folders.size();
    }
    const std::string pair = folders.substr(pos, end - pos);
    const size_t eq = pair.find('=');
    if (eq != std::string::npos && eq > 0 && eq + 1 < pair.size()) {
      const uint32_t title = static_cast<uint32_t>(std::strtoul(pair.substr(0, eq).c_str(), nullptr, 16));
      const std::string folder = pair.substr(eq + 1);
      if (title != 0 && folder.find_first_of("/\\") == std::string::npos && folder != "." &&
          folder != "..") {
        title_folders_[title] = folder;
      }
    }
    pos = end + 1;
  }
}

ContentManager::~ContentManager() = default;

std::filesystem::path ContentManager::ResolveTitleRoot(uint64_t xuid, uint32_t title_id) const {
  (void)xuid;
  if (title_id == kCurrentlyRunningTitleId) {
    title_id = kernel_state_->title_id();
  }
  auto it = title_folders_.find(title_id);
  return root_path_ / (it != title_folders_.end() ? rex::to_path(it->second)
                                                  : rex::to_path(fmt::format("{:08X}", title_id)));
}

bool ContentManager::IsOtherTitle(uint32_t title_id) const {
  return title_id != kCurrentlyRunningTitleId && title_id != kernel_state_->title_id();
}

std::filesystem::path ContentManager::ResolvePackageRoot(uint64_t xuid, XContentType content_type,
                                                         uint32_t title_id) {
  if (content_type == XContentType::kMarketplaceContent && !IsOtherTitle(title_id)) {
    const std::string dlc_root = REXCVAR_GET(dlc_data_root);
    if (!dlc_root.empty()) {
      return rex::to_path(dlc_root);
    }
  }
  // content_root/<title folder>/content_type/
  return ResolveTitleRoot(xuid, title_id) / fmt::format("{:08X}", uint32_t(content_type));
}

std::filesystem::path ContentManager::ResolvePackagePath(uint64_t xuid,
                                                         const XCONTENT_AGGREGATE_DATA& data) {
  uint64_t used_xuid = (data.xuid != uint64_t(-1) && data.xuid != 0) ? uint64_t(data.xuid) : xuid;

  // DLCs are stored in common directory
  if (data.content_type == XContentType::kMarketplaceContent) {
    used_xuid = 0;
  }

  // Content path:
  // content_root/xuid/title_id/content_type/data_file_name/
  auto package_root = ResolvePackageRoot(used_xuid, data.content_type, data.title_id);
  return package_root / rex::to_path(data.file_name());
}

std::filesystem::path ContentManager::ResolvePackageHeaderPath(const std::string_view file_name,
                                                               uint64_t xuid, uint32_t title_id,
                                                               XContentType content_type) const {
  std::string final_name = std::string(file_name) + ".header";

  if (content_type == XContentType::kMarketplaceContent && !IsOtherTitle(title_id)) {
    const std::string dlc_root = REXCVAR_GET(dlc_data_root);
    if (!dlc_root.empty()) {
      return rex::to_path(dlc_root) / kGameContentHeaderDirName / rex::to_path(final_name);
    }
  }

  if (title_id == kCurrentlyRunningTitleId) {
    title_id = kernel_state_->title_id();
  }

  // content_root/<title folder>/Headers/content_type/filename.header
  return ResolveTitleRoot(xuid, title_id) / kGameContentHeaderDirName /
         fmt::format("{:08X}", uint32_t(content_type)) / rex::to_path(final_name);
}

std::vector<XCONTENT_AGGREGATE_DATA> ContentManager::ListContent(uint32_t device_id, uint64_t xuid,
                                                                 XContentType content_type,
                                                                 uint32_t title_id) {
  std::vector<XCONTENT_AGGREGATE_DATA> result;

  if (title_id == kCurrentlyRunningTitleId) {
    title_id = kernel_state_->title_id();
  }

  // One owner per content type: the device (xuid 0) owns marketplace content, the profile the rest.
  if ((xuid == 0) != (content_type == XContentType::kMarketplaceContent)) {
    return result;
  }

  // Search path:
  // content_root/<title folder>/type_name/*
  auto package_root = ResolvePackageRoot(xuid, content_type, title_id);

  // REFII SHADOW: a package whose name a session left empty between SwapIn's two renames.
  {
    std::error_code ec;
    constexpr std::string_view kReplaced = ".replaced";
    constexpr std::string_view kDone = ".done";
    const auto type_dir = PendingPath(package_root / "x").parent_path();
    for (const auto& info : rex::filesystem::ListFiles(type_dir)) {
      const std::string name = rex::path_to_utf8(info.name);
      if (name.size() > kReplaced.size() + 1 && name.front() == '.' && name.ends_with(kReplaced)) {
        const auto package_path = package_root / rex::to_path(name.substr(
                                                     1, name.size() - 1 - kReplaced.size()));
        if (!std::filesystem::exists(package_path, ec)) {
          RestorePending(package_path, kLeftOpen);
        }
      } else if (name.size() > kDone.size() + 1 && name.front() == '.' && name.ends_with(kDone)) {
        // Of a session that ended while it deleted. A copy that has neither its package nor `.replaced`
        // beside it was the deleted package's; one of a package that is only out of reach stays.
        std::lock_guard<std::recursive_mutex> lock(g_pending_mutex);
        const auto package_path = package_root / rex::to_path(name.substr(1, name.size() - 1 - kDone.size()));
        if (std::filesystem::is_directory(package_root, ec) && !std::filesystem::exists(package_path, ec) && !ec &&
            !std::filesystem::exists(PendingSibling(PendingPath(package_path), kReplaced), ec) && !ec) {
          EndPending(package_path);
        }
        std::filesystem::remove_all(type_dir / info.name, ec);
      } else if (std::filesystem::exists(type_dir / info.name / kCreatedMarkerName, ec) &&
                 !GetBeingWritten(package_root / info.name)) {
        RestorePending(package_root / info.name, kLeftOpen);  // A new package that was never finished.
      }
    }
  }

  auto file_infos = rex::filesystem::ListFiles(package_root);

  // NEWEST FIRST. The title takes this list in the order it is handed and never re-sorts it
  // (`sub_82443048` pushes each entry straight into its own vector), so the order IS the game's
  // notion of "latest": the Load Game fan opens on it, and Refii loads index 0 when a co-op
  // joiner accepts from the title with no hero standing. A save is a directory whose package
  // rewrite bumps its write time, which is the right key; the sort is stable so equal times
  // keep directory order.
  std::stable_sort(file_infos.begin(), file_infos.end(),
                   [](const rex::filesystem::FileInfo& a, const rex::filesystem::FileInfo& b) {
                     return a.write_timestamp > b.write_timestamp;
                   });

  for (const auto& file_info : file_infos) {
    if (file_info.type != rex::filesystem::FileInfo::Type::kDirectory) {
      // Directories only.
      continue;
    }
    const std::string entry_name = rex::path_to_utf8(file_info.name);
    if (entry_name.starts_with('.') && entry_name.ends_with(kIncomingSuffix)) {
      continue;  // SwapIn's, of a session that ended in it.
    }
    if (content_type == XContentType::kMarketplaceContent) {
      if (rex::string::string_key_case(std::string_view(entry_name)) ==
              rex::string::string_key_case(std::string_view(kGameContentHeaderDirName)) ||
          rex::string::utf8_starts_with(entry_name, ".")) {
        continue;
      }
    }
    if (content_type != XContentType::kMarketplaceContent && !t_listing_omit.empty() &&
        rex::path_to_utf8(file_info.name) == t_listing_omit) {
      REXSYS_INFO("Content listing: '{}' left out of this listing (the host's omission)", t_listing_omit);
      continue;
    }
    if (content_type != XContentType::kMarketplaceContent && t_omit_partner_saves &&
        IsPartnerSave(package_root / file_info.name)) {
      REXSYS_INFO("Content listing: '{}' left out of player one's list (the couch partner's save)",
                  rex::path_to_utf8(file_info.name));
      continue;
    }

    // A package with no host .header (copied in from another host) takes the fallback record. The
    // header read returns a Win32-style result (X_ERROR_FILE_NOT_FOUND is 2), which XSUCCEEDED passes,
    // so success is tested exactly; the record is zeroed so a failed read never carries the previous one.
    XCONTENT_AGGREGATE_DATA content_data{};
    if (ReadContentHeaderFile(rex::path_to_utf8(file_info.name), xuid, title_id, content_type,
                              content_data) == X_ERROR_SUCCESS) {
      result.emplace_back(std::move(content_data));
    } else {
      content_data.device_id = device_id;
      content_data.content_type = content_type;
      content_data.set_display_name(rex::path_to_utf16(file_info.name));
      content_data.set_file_name(rex::path_to_utf8(file_info.name));
      content_data.title_id = title_id;
      content_data.xuid = xuid;
      result.emplace_back(std::move(content_data));
    }
  }

  return result;
}

std::unique_ptr<ContentPackage> ContentManager::ResolvePackage(
    const std::string_view root_name, uint64_t xuid, const XCONTENT_AGGREGATE_DATA& data) {
  auto package_path = ResolvePackagePath(xuid, data);
  if (!std::filesystem::exists(package_path)) {
    return nullptr;
  }
  auto package = std::make_unique<ContentPackage>(kernel_state_, root_name, data, package_path);
  return package;
}

bool ContentManager::ContentExists(uint64_t xuid, const XCONTENT_AGGREGATE_DATA& data) {
  auto path = ResolvePackagePath(xuid, data);
  return std::filesystem::exists(path);
}

X_RESULT ContentManager::WriteContentHeaderFile(uint64_t xuid, XCONTENT_AGGREGATE_DATA data,
                                                uint32_t license_mask) {
  if (IsOtherTitle(data.title_id)) {
    return X_ERROR_ACCESS_DENIED;
  }
  if (data.title_id == uint32_t(-1)) {
    data.title_id = kernel_state_->title_id();
  }
  if (data.xuid == uint64_t(-1)) {
    data.xuid = xuid;
  }
  uint64_t used_xuid = (data.xuid != uint64_t(-1) && data.xuid != 0) ? uint64_t(data.xuid) : xuid;

  auto header_path =
      ResolvePackageHeaderPath(data.file_name(), used_xuid, data.title_id, data.content_type);
  auto parent_path = header_path.parent_path();

  if (!std::filesystem::exists(parent_path)) {
    if (!std::filesystem::create_directories(parent_path)) {
      return X_ERROR_ACCESS_DENIED;
    }
  }

  rex::filesystem::CreateEmptyFile(header_path);

  auto file = rex::filesystem::OpenFile(header_path, "wb");
  if (!file) {
    return X_ERROR_FILE_NOT_FOUND;
  }
  fwrite(&data, 1, sizeof(XCONTENT_AGGREGATE_DATA), file);
  if (license_mask != 0) {
    fwrite(&license_mask, 1, sizeof(license_mask), file);
  }
  fclose(file);
  return X_ERROR_SUCCESS;
}

X_RESULT ContentManager::ReadContentHeaderFile(const std::string_view file_name, uint64_t xuid,
                                               uint32_t title_id, XContentType content_type,
                                               XCONTENT_AGGREGATE_DATA& data) const {
  auto header_file_path = ResolvePackageHeaderPath(file_name, xuid, title_id, content_type);
  constexpr uint32_t header_size = sizeof(XCONTENT_AGGREGATE_DATA);

  if (!std::filesystem::exists(header_file_path)) {
    return X_ERROR_FILE_NOT_FOUND;
  }

  auto file = rex::filesystem::OpenFile(header_file_path, "rb");
  if (!file) {
    return X_ERROR_FILE_NOT_FOUND;
  }

  auto file_size = std::filesystem::file_size(header_file_path);
  if (file_size < header_size) {
    fclose(file);
    return X_ERROR_FILE_NOT_FOUND;
  }

  std::array<uint8_t, header_size> buffer;
  size_t result = fread(buffer.data(), 1, header_size, file);
  fclose(file);

  if (result != header_size) {
    return X_ERROR_FILE_NOT_FOUND;
  }

  std::memcpy(&data, buffer.data(), buffer.size());
  return X_ERROR_SUCCESS;
}

X_RESULT ContentManager::CreateContent(const std::string_view root_name, uint64_t xuid,
                                       const XCONTENT_AGGREGATE_DATA& data) {
  if (IsOtherTitle(data.title_id)) {
    return X_ERROR_ACCESS_DENIED;
  }
  {
    auto global_lock = global_critical_region_.Acquire();
    if (open_packages_.count(string::string_key_case(root_name))) {
      return X_ERROR_ALREADY_EXISTS;
    }
  }

  auto package_path = ResolvePackagePath(xuid, data);
  if (std::filesystem::exists(package_path)) {
    return X_ERROR_ALREADY_EXISTS;
  }
  // REFII SHADOW: a copy without its package is either half put back (ListContent) or of a package
  // somebody deleted from outside, which must not come back over the new one.
  {
    std::lock_guard<std::recursive_mutex> lock(g_pending_mutex);
    std::error_code ec;
    const auto pending = PendingPath(package_path);
    const auto replaced = PendingSibling(pending, ".replaced");
    if (std::filesystem::exists(replaced, ec)) {
      if (std::filesystem::exists(pending, ec)) {
        if (RestorePending(package_path, kLeftOpen) && std::filesystem::exists(package_path, ec)) {
          return X_ERROR_ALREADY_EXISTS;
        }
        g_save_failed = 1;
        return X_ERROR_ACCESS_DENIED;
      }
      // Left over from a package that is gone since: it must not block the name.
      KeepAside(replaced, package_path, "a replaced state of a deleted package was left");
    }
    EndPending(package_path);
    BeginPending(package_path, /*created=*/true);
    std::filesystem::create_directories(package_path, ec);
    if (ec) {
      EndPending(package_path);
      NotBeingWritten(package_path);
      g_save_failed = 1;
      return X_ERROR_ACCESS_DENIED;
    }
  }
  auto package = ResolvePackage(root_name, xuid, data);
  assert_not_null(package);

  {
    auto global_lock = global_critical_region_.Acquire();
    if (open_packages_.count(string::string_key_case(root_name))) {
      return X_ERROR_ALREADY_EXISTS;
    }
    open_packages_.insert({string::string_key_case::create(root_name), package.release()});
  }
  return X_ERROR_SUCCESS;
}

X_RESULT ContentManager::OpenContent(const std::string_view root_name, uint64_t xuid,
                                     const XCONTENT_AGGREGATE_DATA& data,
                                     uint32_t& content_license) {
  {
    auto global_lock = global_critical_region_.Acquire();
    if (open_packages_.count(string::string_key_case(root_name))) {
      return X_ERROR_ALREADY_EXISTS;
    }
  }

  auto package_path = ResolvePackagePath(xuid, data);
  const bool is_marketplace = data.content_type == XContentType::kMarketplaceContent;
  const bool read_only = IsOtherTitle(data.title_id) || is_marketplace;
  if (!read_only) {
    if (!RestorePending(package_path, kLeftOpen)) {
      g_save_failed = 1;
      return X_ERROR_ACCESS_DENIED;
    }
  }
  if (!std::filesystem::exists(package_path)) {
    return X_ERROR_FILE_NOT_FOUND;
  }
  // Another title's content mounts read-only: open-existing is all XAM grants it (F2 TU1
  // lhXam_XamContentCreateInternal 0x82cc4138: an alternate title with a disposition other
  // than 3 returns 5; F3 sub_822FA998 opens Fable 2's packages with 3 and reads HeroSave.bin).
  // Marketplace DLC also mounts read-only so huge packages never copy into refii-pending.
  auto package = std::make_unique<ContentPackage>(kernel_state_, root_name, data, package_path,
                                                  read_only);
  if (!read_only) {
    if (auto* device = PackageDevice(kernel_state_, root_name)) {
      device->set_prepare_write(
          [package_path] { return BeginPending(package_path, /*created=*/false); });
    } else {
      BeginPending(package_path, /*created=*/false);
    }
  }
  // The record's own title: a cross-title open reads that title's header, not the running one's.
  package->LoadPackageLicenseMask(
      ResolvePackageHeaderPath(data.file_name(), xuid, data.title_id, data.content_type));
  content_license = is_marketplace ? 0xFFFFFFFFu : package->GetPackageLicense();

  {
    auto global_lock = global_critical_region_.Acquire();
    if (open_packages_.count(string::string_key_case(root_name))) {
      return X_ERROR_ALREADY_EXISTS;
    }
    open_packages_.insert({string::string_key_case::create(root_name), package.release()});
  }
  return X_ERROR_SUCCESS;
}

X_RESULT ContentManager::CloseContent(const std::string_view root_name) {
  ContentPackage* package = nullptr;
  {
    auto global_lock = global_critical_region_.Acquire();
    // Some games use different casing between Create and Close (e.g. "save" vs "SAVE")
    auto it = open_packages_.find(string::string_key_case(root_name));
    if (it == open_packages_.end()) {
      return X_ERROR_FILE_NOT_FOUND;
    }
    package = DetachPackage(it);
  }
  const auto package_path = package->package_path();
  const bool is_marketplace =
      package->GetPackageContentData().content_type == XContentType::kMarketplaceContent;
  const auto* device = PackageDevice(kernel_state_, root_name);
  const bool write_failed = device && device->has_failed_writes();
  delete package;
  if (!is_marketplace && !FinishPending(package_path, write_failed)) {
    return X_ERROR_FUNCTION_FAILED;
  }
  return X_ERROR_SUCCESS;
}

X_RESULT ContentManager::GetContentThumbnail(uint64_t xuid, const XCONTENT_AGGREGATE_DATA& data,
                                             std::vector<uint8_t>* buffer) {
  auto global_lock = global_critical_region_.Acquire();
  auto package_path = ResolvePackagePath(xuid, data);
  auto thumb_path = package_path / kThumbnailFileName;
  if (std::filesystem::exists(thumb_path)) {
    auto file = rex::filesystem::OpenFile(thumb_path, "rb");
    fseek(file, 0, SEEK_END);
    size_t file_len = ftell(file);
    fseek(file, 0, SEEK_SET);
    buffer->resize(file_len);
    fread(const_cast<uint8_t*>(buffer->data()), 1, buffer->size(), file);
    fclose(file);
    return X_ERROR_SUCCESS;
  } else {
    return X_ERROR_FILE_NOT_FOUND;
  }
}

X_RESULT ContentManager::SetContentThumbnail(uint64_t xuid, const XCONTENT_AGGREGATE_DATA& data,
                                             std::vector<uint8_t> buffer) {
  if (IsOtherTitle(data.title_id)) {
    return X_ERROR_ACCESS_DENIED;
  }
  auto global_lock = global_critical_region_.Acquire();
  auto package_path = ResolvePackagePath(xuid, data);
  std::filesystem::create_directories(package_path);
  if (std::filesystem::exists(package_path)) {
    auto thumb_path = package_path / kThumbnailFileName;
    auto file = rex::filesystem::OpenFile(thumb_path, "wb");
    fwrite(buffer.data(), 1, buffer.size(), file);
    fclose(file);
    return X_ERROR_SUCCESS;
  } else {
    return X_ERROR_FILE_NOT_FOUND;
  }
}

X_RESULT ContentManager::DeleteContent(uint64_t xuid, const XCONTENT_AGGREGATE_DATA& data) {
  if (IsOtherTitle(data.title_id)) {
    return X_ERROR_ACCESS_DENIED;
  }
  auto global_lock = global_critical_region_.Acquire();

  if (IsContentOpen(data)) {
    // TODO(Gliniak): Get real error code for this case.
    return X_ERROR_ACCESS_DENIED;
  }

  auto package_path = ResolvePackagePath(xuid, data);
  std::error_code ec;
  const bool dir_removed = data.content_type != XContentType::kMarketplaceContent
                               ? RemovePackage(package_path, ec)
                               : std::filesystem::remove_all(package_path, ec) > 0;
  if (ec) {
    return X_ERROR_ACCESS_DENIED;
  }

  uint64_t used_xuid = (data.xuid != uint64_t(-1) && data.xuid != 0) ? uint64_t(data.xuid) : xuid;
  auto header_path =
      ResolvePackageHeaderPath(data.file_name(), used_xuid, data.title_id, data.content_type);
  std::error_code ec2;
  bool header_removed = std::filesystem::remove(header_path, ec2);

  if (dir_removed || header_removed) {
    return X_ERROR_SUCCESS;
  }
  return X_ERROR_FILE_NOT_FOUND;
}

X_RESULT ContentManager::UnmountContent(uint64_t xuid, const XCONTENT_AGGREGATE_DATA& data) {
  ContentPackage* package = nullptr;
  std::string package_root_name;
  {
    auto global_lock = global_critical_region_.Acquire();
    auto it = FindOpenPackageByData(data);
    if (it == open_packages_.end()) {
      return X_ERROR_FILE_NOT_FOUND;
    }
    package_root_name = std::string(it->first.view());
    package = DetachPackage(it);
  }
  const auto package_path = package->package_path();
  const bool is_marketplace =
      package->GetPackageContentData().content_type == XContentType::kMarketplaceContent;
  const auto* device = PackageDevice(kernel_state_, package_root_name);
  const bool write_failed = device && device->has_failed_writes();
  delete package;
  if (!is_marketplace && !FinishPending(package_path, write_failed)) {
    return X_ERROR_FUNCTION_FAILED;
  }
  return X_ERROR_SUCCESS;
}

X_RESULT ContentManager::UnmountAndDeleteContent(uint64_t xuid,
                                                 const XCONTENT_AGGREGATE_DATA& data) {
  if (IsOtherTitle(data.title_id)) {
    return X_ERROR_ACCESS_DENIED;
  }
  // Unmount phase: tolerant of not-mounted state
  ContentPackage* package = nullptr;
  {
    auto global_lock = global_critical_region_.Acquire();
    auto it = FindOpenPackageByData(data);
    if (it != open_packages_.end()) {
      package = DetachPackage(it);
    }
  }
  delete package;

  // Delete phase: remove package directory and .header file
  auto package_path = ResolvePackagePath(xuid, data);

  uint64_t used_xuid = (data.xuid != uint64_t(-1) && data.xuid != 0) ? uint64_t(data.xuid) : xuid;
  auto header_path =
      ResolvePackageHeaderPath(data.file_name(), used_xuid, data.title_id, data.content_type);

  std::error_code ec;
  const bool dir_removed = data.content_type != XContentType::kMarketplaceContent
                               ? RemovePackage(package_path, ec)
                               : std::filesystem::remove_all(package_path, ec) > 0;
  if (ec) {
    return X_ERROR_ACCESS_DENIED;
  }

  std::error_code ec2;
  bool header_removed = std::filesystem::remove(header_path, ec2);

  if (dir_removed || header_removed) {
    return X_ERROR_SUCCESS;
  }
  return X_ERROR_FILE_NOT_FOUND;
}

std::filesystem::path ContentManager::ResolveGameUserContentPath() {
  // content_root/<title folder>/profile: the root is the profile, so the profile's name picks
  // no folder (it changes with RexNet on or off; the settings must not).
  return ResolveTitleRoot(kernel_state_->user_profile()->xuid(), kCurrentlyRunningTitleId) /
         kGameUserContentDirName;
}

std::unordered_map<string::string_key_case, ContentPackage*,
                   string::string_key_case::Hash>::iterator
ContentManager::FindOpenPackageByData(const XCONTENT_AGGREGATE_DATA& data) {
  // Resolve kCurrentlyRunningTitleId so both sides compare actual title IDs.
  uint32_t query_title = data.title_id;
  if (query_title == kCurrentlyRunningTitleId) {
    query_title = kernel_state_->title_id();
  }

  for (auto it = open_packages_.begin(); it != open_packages_.end(); ++it) {
    const auto& pkg = it->second->GetPackageContentData();

    uint32_t pkg_title = pkg.title_id;
    if (pkg_title == kCurrentlyRunningTitleId) {
      pkg_title = kernel_state_->title_id();
    }

    // Match on content_type + file_name + resolved title_id.
    // device_id is a virtual storage selector, not a content identifier.
    if (data.content_type == pkg.content_type && data.file_name() == pkg.file_name() &&
        query_title == pkg_title) {
      return it;
    }
  }
  return open_packages_.end();
}

ContentPackage* ContentManager::DetachPackage(
    std::unordered_map<string::string_key_case, ContentPackage*,
                       string::string_key_case::Hash>::iterator it) {
  // REFII SHADOW: no CloseOpenedFilesFromContent here - see ~ContentPackage.
  ContentPackage* package = it->second;
  open_packages_.erase(it);
  return package;
}

bool ContentManager::IsContentOpen(const XCONTENT_AGGREGATE_DATA& data) const {
  return std::any_of(open_packages_.cbegin(), open_packages_.cend(), [&data](const auto& content) {
    return data == content.second->GetPackageContentData();
  });
}

std::filesystem::path ContentManager::GetOpenPackagePath(const std::string_view root_name) const {
  auto it = open_packages_.find(string::string_key_case(root_name));
  if (it == open_packages_.end()) {
    return {};
  }
  return it->second->package_path();
}

void ContentManager::CloseOpenedFilesFromContent(const std::string_view root_name) {
  // TODO(Gliniak): Cleanup this code to care only about handles
  // related to provided content
  const std::vector<object_ref<XFile>> all_files_handles =
      kernel_state_->object_table()->GetObjectsByType<XFile>(XObject::Type::File);

  std::string resolved_path = "";
  kernel_state_->file_system()->FindSymbolicLink(std::string(root_name) + ':', resolved_path);

  for (const object_ref<XFile>& file : all_files_handles) {
    std::string file_path = file->entry()->absolute_path();
    bool is_file_inside_content = rex::string::utf8_starts_with(file_path, resolved_path);

    if (is_file_inside_content) {
      file->ReleaseHandle();
    }
  }
}

static X_RESULT ExtractEntry(rex::filesystem::Entry* entry,
                             const std::filesystem::path& base_path) {
  auto dest_path = base_path / rex::to_path(rex::string::utf8_fix_path_separators(entry->path()));

  if (entry->attributes() & rex::filesystem::kFileAttributeDirectory) {
    std::error_code ec;
    std::filesystem::create_directories(dest_path, ec);
    if (ec) {
      return X_ERROR_ACCESS_DENIED;
    }
    return X_ERROR_SUCCESS;
  }

  // Ensure parent directory exists
  std::error_code ec;
  std::filesystem::create_directories(dest_path.parent_path(), ec);

  rex::filesystem::File* in_file = nullptr;
  X_STATUS status = entry->Open(rex::filesystem::FileAccess::kFileReadData, &in_file);
  if (status != X_STATUS_SUCCESS) {
    return X_ERROR_ACCESS_DENIED;
  }

  auto out_file = rex::filesystem::OpenFile(dest_path, "wb");
  if (!out_file) {
    in_file->Destroy();
    return X_ERROR_ACCESS_DENIED;
  }

  constexpr size_t kBufferSize = 4 * 1024 * 1024;  // 4 MiB
  auto buffer = std::make_unique<uint8_t[]>(kBufferSize);
  size_t remaining = entry->size();
  size_t offset = 0;

  while (remaining > 0) {
    size_t bytes_read = 0;
    size_t to_read = std::min(remaining, kBufferSize);
    in_file->ReadSync(std::span<uint8_t>(buffer.get(), to_read), offset, &bytes_read);
    if (bytes_read == 0) {
      break;
    }
    fwrite(buffer.get(), 1, bytes_read, out_file);
    offset += bytes_read;
    remaining -= bytes_read;
  }

  fclose(out_file);
  in_file->Destroy();
  return X_ERROR_SUCCESS;
}

X_RESULT ContentManager::InstallContent(const std::filesystem::path& package_path) {
  if (!std::filesystem::exists(package_path)) {
    return X_ERROR_FILE_NOT_FOUND;
  }

  // Mount the STFS package as a virtual filesystem device
  auto device = std::make_unique<rex::filesystem::StfsContainerDevice>("", package_path);
  if (!device->Initialize()) {
    return X_ERROR_ACCESS_DENIED;
  }

  // Derive install destination:
  // root_path_/0000000000000000/{title_id}/00000002/{filename}/
  auto file_name = rex::path_to_utf8(package_path.filename());

  XCONTENT_AGGREGATE_DATA content_data;
  content_data.device_id = static_cast<uint32_t>(DummyDeviceId::HDD);
  content_data.content_type = XContentType::kMarketplaceContent;
  content_data.title_id = kernel_state_->title_id();
  content_data.xuid = 0;
  content_data.set_file_name(file_name);

  // Read display name from STFS metadata
  auto display_name = device->header().metadata.display_name(rex::system::XLanguage::kEnglish);
  if (!display_name.empty()) {
    content_data.set_display_name(display_name);
  } else {
    content_data.set_display_name(rex::path_to_utf16(package_path.filename()));
  }

  auto install_path = ResolvePackagePath(0, content_data);

  // Create destination directory
  std::error_code ec;
  std::filesystem::create_directories(install_path, ec);
  if (ec) {
    return X_ERROR_ACCESS_DENIED;
  }

  // Extract all files breadth-first
  auto* root = device->ResolvePath("");
  if (!root) {
    return X_ERROR_ACCESS_DENIED;
  }

  std::queue<rex::filesystem::Entry*> queue;
  queue.push(root);

  while (!queue.empty()) {
    auto* entry = queue.front();
    queue.pop();

    for (auto& child : entry->children()) {
      queue.push(child.get());
    }

    auto result = ExtractEntry(entry, install_path);
    if (result != X_ERROR_SUCCESS) {
      return result;
    }
  }

  // Compute license mask from STFS header licenses
  uint32_t license_mask = 0;
  for (size_t i = 0; i < 0x10; i++) {
    if (device->header().header.licenses[i].license_flags) {
      license_mask |= device->header().header.licenses[i].license_bits;
    }
  }

  // Write .header file
  return WriteContentHeaderFile(0, content_data, license_mask);
}

}  // namespace xam
}  // namespace system
}  // namespace rex

// REFII SHADOW: the package named `file_name` is left out of every user-content listing this thread
// makes until it is called again with null or "" (ContentManager::ListContent).
extern "C" void RefiiContentListingOmit(const char* file_name) {
  rex::system::xam::t_listing_omit = file_name != nullptr ? file_name : "";
}

// REFII SHADOW: 1 while a save package is part-written, so that a quit can let it finish
// (src/hostcore/src/lifecycle.cpp).
extern "C" int32_t RefiiContentWriteInProgress() {
  std::lock_guard<std::mutex> lock(rex::system::xam::g_being_written_mutex);
  return rex::system::xam::g_being_written.empty() ? 0 : 1;
}

// REFII SHADOW: 1 when the disk refused a save (it could not be copied aside, opened, written or flushed;
// the last good state stays) since this was last asked. The titles' save writers ask before and after.
extern "C" int32_t RefiiContentTakeSaveFailure() {
  return rex::system::xam::g_save_failed.exchange(0);
}

// REFII SHADOW: while `on`, every save the couch partner's hero was last written into is left out of the
// user-content listings this thread makes (ContentManager::ListContent).
extern "C" void RefiiContentListingOmitPartnerSaves(int32_t on) {
  rex::system::xam::t_omit_partner_saves = on != 0;
}
