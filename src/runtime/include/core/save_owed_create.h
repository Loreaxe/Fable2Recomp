// refii - THE CREATE A NEW HERO'S SAVE STILL OWES, when the disk refused it.
//
// In both titles only the save create (Fable 3 TU3 sub_822F85A8 / disc sub_822F4D00, Fable 2 TU1
// sub_82445050 / disc sub_824E8648) writes SaveUID.bin and names the save (the manager's +0; Fable 3's player
// two +4). A new game's create that is refused answers 0, and nobody looks. The next save finds no name, takes
// the first free one (Fable 3 sub_822F8020 -> sub_822F8160, Fable 2 sub_82444C40 -> sub_82444DA8: the function
// the create itself takes it from) and writes a package without SaveUID.bin: it is in the list, and after a
// restart the game says it is corrupted and cannot be loaded.
//
// So the create is run first, before the hero's next package. It names the same free save, and the writer
// goes on as after a create that was not refused. A name the manager held when the create was refused is not
// this hero's (another hero's, played before in this run, or that of the save that was not made): nothing is
// written there. Player two is not here: without a name its writer returns before any package (Fable 3
// 0x822F9130, Fable 2 0x8244564C).

#pragma once

#include <cstdint>
#include <string>
#include <string_view>

namespace refii::saves {

class OwedCreate {
 public:
  /// The create for `user` ran; `made`: the save is there; `named`: the save the manager names after it.
  void Created(uint32_t user, bool made, std::string_view named) {
    if (!made) {
      owed_ = true;
      user_ = user;
      named_ = named;
    } else if (user == user_) {
      owed_ = false;
    }
  }

  /// Whether `user`'s create has to run before its next package. `named`: the save the manager names now;
  /// another one than at the refusal was loaded since, and has its SaveUID.bin.
  bool Owes(uint32_t user, std::string_view named) {
    if (owed_ && user == user_ && !named.empty() && named != named_) {
      owed_ = false;
    }
    return owed_ && user == user_;
  }

 private:
  bool owed_ = false;
  uint32_t user_ = 0u;
  std::string named_;
};

}  // namespace refii::saves
