// refii - the guest's achievements, kept by the host
//
// Godot owns achievements: what the guest writes is recorded into the seam and read out by the host
// bridge (Engine_Achievements), and what the guest reads back is what Godot stated for the save the
// user's hero came from. The SDK's own unlock file is not used.

#pragma once

#include <cstdint>
#include <optional>

#include <achievement/achievement_runtime.h>

#include <rex/xam/achievement_manager.h>

namespace refii::host {

class HostAchievementStore final : public rex::xam::IAchievementStore {
public:
  void RecordUnlock(uint32_t user_index, uint32_t id) override {
    const refii::achievement::AchievementWrite write{user_index, id};
    refii::achievement::RecordAchievementWrites({&write, 1});
  }

  std::optional<uint64_t> GetUnlockTime(uint32_t user_index, uint32_t id) const override {
    const uint64_t time = refii::achievement::GetUserAchievementUnlockTime(user_index, id);
    return time != 0u ? std::optional<uint64_t>(time) : std::nullopt;
  }
};

}  // namespace refii::host
