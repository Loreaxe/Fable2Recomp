#pragma once

// The last value each UI writer stated, so a repeat is not posted to Godot again. Free of the guest's
// headers, so the rule is tested natively (Fable3/src/hostbridge/tests/stated_values_test.cpp).
//
// VISIBILITY AND OPACITY ARE ONE THING TO THE ELEMENT. Setting an opacity also shows or hides, and
// Godot follows that: an opacity stated after a hide takes the hide's place. So a new value on one of
// the two makes the other's last value stale, and the next write of it is news even when it says what
// it said before: hide, opacity 100, hide must reach Godot as three statements, not two.

#include <cstddef>
#include <cstdint>
#include <functional>
#include <string>
#include <unordered_map>

namespace refii::fable3 {

inline constexpr uint32_t kVisibleChannel = 2u;
inline constexpr uint32_t kOpacityChannel = 9u;

/// (channel, presentation, element, path) -> the hash of the last value posted. Not locked: the
/// caller holds its own mutex.
class StatedValues {
 public:
  static constexpr size_t kMaxValues = 16384u;

  /// Whether the value differs from the last one stated on this key (and records it).
  bool Changed(uint32_t channel, uint32_t presentation, uint32_t element, const std::string& path, size_t value) {
    if (last_.size() > kMaxValues) {
      last_.clear();
    }
    auto [it, inserted] = last_.emplace(KeyOf(channel, presentation, element, path), value);
    if (!inserted && it->second == value) {
      return false;
    }
    it->second = value;
    if (channel == kVisibleChannel) {
      last_.erase(KeyOf(kOpacityChannel, presentation, element, path));
    } else if (channel == kOpacityChannel) {
      last_.erase(KeyOf(kVisibleChannel, presentation, element, path));
    }
    return true;
  }

  void Clear() { last_.clear(); }

 private:
  static size_t KeyOf(uint32_t channel, uint32_t presentation, uint32_t element, const std::string& path) {
    size_t key = std::hash<std::string>{}(path);
    key ^= (static_cast<size_t>(channel) << 1) + 0x9E3779B97F4A7C15ull + (key << 6) + (key >> 2);
    key ^= (static_cast<size_t>(element) << 3) + 0x9E3779B97F4A7C15ull + (key << 6) + (key >> 2);
    if (element == 0u) {
      key ^= (static_cast<size_t>(presentation) << 5) + 0x9E3779B97F4A7C15ull + (key << 6) + (key >> 2);
    }
    return key;
  }

  std::unordered_map<size_t, size_t> last_;
};

}  // namespace refii::fable3
