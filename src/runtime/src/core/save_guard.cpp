#include "core/save_guard.h"

#include <algorithm>
#include <cstdlib>
#include <system_error>

#include "core/trial_switches.h"

namespace refii::saves {

namespace fs = std::filesystem;

bool FindTrialRoot(fs::path& out, std::string& error) {
  out.clear();
  const char* const stated = std::getenv(kTrialRootVariable);
  if (stated == nullptr || *stated == '\0') {
    error = std::string(kTrialRootVariable) + " is not set";
    return false;
  }
  const fs::path root(stated);
  if (!root.is_absolute()) {
    error = std::string(kTrialRootVariable) + " is not an absolute path: " + root.string();
    return false;
  }
  std::error_code failed;
  const fs::path real = fs::canonical(root, failed);
  if (failed || !fs::is_directory(real, failed)) {
    error = "the trial save folder does not exist: " + root.string();
    return false;
  }
  if (!fs::is_regular_file(real / kTrialMarkerName, failed)) {
    error = "the folder is not marked as a trial save folder (no " +
            std::string(kTrialMarkerName) + " in it): " + real.string();
    return false;
  }
  // A link inside it could lead back out to the real saves.
  for (fs::recursive_directory_iterator item(real, failed), end; !failed && item != end;
       item.increment(failed)) {
    std::error_code unread;
    if (item->is_symlink(unread) || unread) {
      error = "the trial save folder holds a link: " + item->path().string();
      return false;
    }
  }
  if (failed) {
    error = "the trial save folder cannot be read: " + real.string();
    return false;
  }
  out = real;
  return true;
}

bool MayWrite([[maybe_unused]] const fs::path& path) {
#if !REFII_TRIAL_SAVES
  return true;
#else
  // Looked up every time: writes of save data are rare, and a folder that lost its mark since is
  // one this must stop writing to.
  fs::path root;
  std::string error;
  if (path.empty() || !FindTrialRoot(root, error)) {
    return false;
  }
  std::error_code failed;
  const fs::path real = fs::weakly_canonical(path, failed);
  if (failed) {
    return false;
  }
  const auto [in_root, in_path] =
      std::mismatch(root.begin(), root.end(), real.begin(), real.end());
  return in_root == root.end();
#endif
}

}  // namespace refii::saves
