// refii - which UI statements are posted again (Fable3/src/hooks/src/stated_values.h): a repeat is
// not, except that a new visibility and a new opacity each make the other's last value stale.
// Header-only, no guest. Exits non-zero on the first difference.

#include <cstdio>
#include <string>

#include "stated_values.h"

using namespace refii::fable3;

namespace {

int g_failed = 0;

void Check(bool ok, const char* what) {
  if (!ok) {
    ++g_failed;
    std::printf("FAILED: %s\n", what);
  }
}

constexpr uint32_t kPres = 0x40001000u;
constexpr uint32_t kElem = 0x43000001u;
constexpr size_t kShown = 1u;
constexpr size_t kHidden = 2u;
constexpr size_t kFull = 0x42C80000u;  // 100.0f
constexpr size_t kHalf = 0x42480000u;  // 50.0f

}  // namespace

int main() {
  const std::string path = "Buttons.Button1";
  const std::string other = "Buttons.Button2";

  {
    StatedValues said;
    Check(said.Changed(kVisibleChannel, kPres, kElem, path, kHidden), "the first hide is posted");
    Check(!said.Changed(kVisibleChannel, kPres, kElem, path, kHidden), "a repeated hide is not");
    Check(said.Changed(kOpacityChannel, kPres, kElem, path, kFull), "the opacity after it is posted");
    Check(said.Changed(kVisibleChannel, kPres, kElem, path, kHidden), "the same hide after an opacity is posted again");
    Check(said.Changed(kOpacityChannel, kPres, kElem, path, kFull), "and the same opacity after that hide");
    Check(!said.Changed(kOpacityChannel, kPres, kElem, path, kFull), "a repeated opacity is not");
    Check(said.Changed(kVisibleChannel, kPres, kElem, path, kShown), "a show is posted");
  }
  {
    // A repeat states nothing new, so it leaves the other channel's value alone.
    StatedValues said;
    said.Changed(kVisibleChannel, kPres, kElem, path, kHidden);
    said.Changed(kOpacityChannel, kPres, kElem, path, kHalf);
    Check(!said.Changed(kOpacityChannel, kPres, kElem, path, kHalf), "the repeat is dropped");
    Check(said.Changed(kVisibleChannel, kPres, kElem, path, kHidden), "the hide was already stale");
    Check(!said.Changed(kVisibleChannel, kPres, kElem, path, kHidden), "and is known again");
  }
  {
    // Only the same element's pair, and only these two channels.
    StatedValues said;
    said.Changed(kVisibleChannel, kPres, kElem, other, kHidden);
    said.Changed(kVisibleChannel, kPres, kElem + 1u, path, kHidden);
    said.Changed(1u, kPres, kElem, path, 7u);
    said.Changed(6u, kPres, kElem, path, 1u);
    said.Changed(kOpacityChannel, kPres, kElem, path, kFull);
    said.Changed(kVisibleChannel, kPres, kElem, path, kHidden);
    Check(!said.Changed(kVisibleChannel, kPres, kElem, other, kHidden), "another path keeps its value");
    Check(!said.Changed(kVisibleChannel, kPres, kElem + 1u, path, kHidden), "another element keeps its value");
    Check(!said.Changed(1u, kPres, kElem, path, 7u), "the text keeps its value");
    Check(!said.Changed(6u, kPres, kElem, path, 1u), "the active state keeps its value");
  }
  {
    // A path with no element is keyed by its presentation as well.
    StatedValues said;
    said.Changed(kVisibleChannel, kPres, 0u, path, kHidden);
    said.Changed(kOpacityChannel, kPres + 4u, 0u, path, kFull);
    Check(!said.Changed(kVisibleChannel, kPres, 0u, path, kHidden), "another presentation's opacity does not count");
    said.Changed(kOpacityChannel, kPres, 0u, path, kFull);
    Check(said.Changed(kVisibleChannel, kPres, 0u, path, kHidden), "its own does");
    said.Clear();
    Check(said.Changed(kOpacityChannel, kPres, 0u, path, kFull), "everything is news after a clear");
  }

  if (g_failed != 0) {
    return 1;
  }
  std::puts("stated_values: ok");
  return 0;
}
