// The temporary hero of a Fable 3 hero-only save (Fable3/src/hooks/src/save_temporary_hero.h), over a
// made-up entity manager that does what the game's writer does.
// Build: c++ -std=c++20 -I Fable3/src/hooks/src tools/tests/f3_save_temporary_hero_test.cpp && ./a.out

#include <cstdint>
#include <cstdio>
#include <set>

#include "save_temporary_hero.h"

using refii::fable3::t_temporary_hero;

namespace {

int g_failed = 0;
void Check(bool ok, const char* what) {
  if (!ok) {
    std::printf("f3_save_temporary_hero: FAILED %s\n", what);
    ++g_failed;
  }
}

struct World {
  std::set<uint32_t> entities{0x40001000u, 0x40002000u};  // hero one, hero two
  uint8_t loading = 0;
  uint32_t next = 0x40010000u;

  uint32_t Add() {
    const uint32_t entity = next += 0x100u;
    entities.insert(entity);
    t_temporary_hero.Added(entity, loading);
    return entity;
  }
  void Destroy(uint32_t entity) {
    entities.erase(entity);
    t_temporary_hero.Destroyed(entity);
  }

  // sub_822FA3C0 with 3: the save that is there as a second hero, the open, the copy, the write.
  bool Write(bool save_there, bool opens, bool writes) {
    uint32_t second = 0;
    if (save_there) {
      loading = 1;
      second = Add();
      loading = 0;
    }
    if (!opens) {
      return false;
    }
    if (second != 0) {
      const uint32_t item = Add();  // the copy's items
      Destroy(item);
      loading = 1;
      loading = 0;
      Destroy(second);
    }
    return writes;
  }

  // The writer's hook (mod_events_hooks.cpp).
  bool Hooked(bool save_there, bool opens, bool writes) {
    t_temporary_hero.Begin();
    const bool ok = Write(save_there, opens, writes);
    if (const uint32_t left = t_temporary_hero.End(); left != 0) {
      Destroy(left);
    }
    return ok;
  }
};

}  // namespace

int main() {
  World bare;
  const std::set<uint32_t> heroes = bare.entities;
  bare.Write(true, false, false);
  Check(bare.entities.size() == 3, "the made-up writer leaves a second hero, as the game's does");

  World world;
  Check(!world.Hooked(true, false, false) && world.entities == heroes, "refused over an old save");
  Check(!world.Hooked(true, false, false) && world.entities == heroes, "refused a second time");
  Check(!world.Hooked(false, false, false) && world.entities == heroes, "refused, no save there yet");
  Check(!world.Hooked(true, true, false) && world.entities == heroes, "opened, the write failed");
  Check(world.Hooked(true, true, true) && world.entities == heroes, "written");
  Check(world.Hooked(false, true, true) && world.entities == heroes, "written for the first time");

  // Outside a hero-only writer nothing is remembered, so nothing is ever taken out.
  world.loading = 1;
  const uint32_t other = world.Add();
  world.loading = 0;
  Check(t_temporary_hero.End() == 0 && world.entities.count(other) == 1, "an entity loaded outside the writer stays");
  t_temporary_hero.Begin();
  const uint32_t spawned = world.Add();
  Check(t_temporary_hero.End() == 0 && world.entities.count(spawned) == 1, "an ordinary entity stays");

  if (g_failed == 0) {
    std::puts("f3_save_temporary_hero: ok");
  }
  return g_failed == 0 ? 0 : 1;
}
