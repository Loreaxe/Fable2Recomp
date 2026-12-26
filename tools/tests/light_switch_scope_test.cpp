// One light switch, one statement (Fable2/src/vfs/include/core/light_switch_scope.h): the light's
// packet hook states a light only when its call did not come from inside Light.SetAsActive, whose
// own hook states it. The end of a fade out, which calls the packet function from the per-tick
// update, is outside a switch and is stated.
// Build: c++ -std=c++20 -pthread -I Fable2/src/vfs/include tools/tests/light_switch_scope_test.cpp && ./a.out

#include <cassert>
#include <cstdio>
#include <thread>

#include "core/light_switch_scope.h"

using refii::lighting::LightSwitchScope;
using refii::lighting::PacketStatesLight;

namespace {

int g_events = 0;

// The two hooks as lighting_world_hooks.cpp has them, with a counter for the event ring.
void PacketHook() {
  if (PacketStatesLight()) {
    ++g_events;
  }
}

void SwitchHook(bool calls_packet) {
  {
    const LightSwitchScope in_switch;
    if (calls_packet) {
      PacketHook();
    }
  }
  ++g_events;
}

}  // namespace

int main() {
  // The fade's end and a restatement to a partner: no switch around the call, so it is stated.
  assert(!LightSwitchScope::Inside());
  assert(PacketStatesLight());
  PacketHook();
  assert(g_events == 1);

  // A switch on, or off without a fade: the game calls the packet function inside it. One event.
  g_events = 0;
  SwitchHook(true);
  assert(g_events == 1);
  assert(!LightSwitchScope::Inside());

  // A switch off with a fade: no packet inside it; the switch states what it left, and the
  // fade's end states the light going off later. Two changes of what Godot is told, two events.
  g_events = 0;
  SwitchHook(false);
  PacketHook();
  assert(g_events == 2);

  // The played test's mass switch: 243 switches gave 487 events; now 243.
  g_events = 0;
  for (int i = 0; i < 243; ++i) {
    SwitchHook(true);
  }
  assert(g_events == 243);

  // A switch inside a switch (a script's handler switching another light) still closes right.
  {
    const LightSwitchScope outer;
    {
      const LightSwitchScope inner;
      assert(!PacketStatesLight());
    }
    assert(!PacketStatesLight());
  }
  assert(PacketStatesLight());

  // The depth is the calling thread's own: a switch running on one thread does not silence a
  // fade's end on another.
  {
    const LightSwitchScope in_switch;
    bool other_thread_states = false;
    std::thread other([&] { other_thread_states = PacketStatesLight(); });
    other.join();
    assert(other_thread_states);
    assert(!PacketStatesLight());
  }

  std::puts("light_switch_scope_test: ok");
  return 0;
}
