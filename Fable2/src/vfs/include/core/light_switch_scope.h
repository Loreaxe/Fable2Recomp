// refii — ONE LIGHT SWITCH, ONE STATEMENT (hooks/lighting_world_hooks.cpp).
//
// Light.SetAsActive (TU1 0x825C1A30 / disc 0x8255EC08) is stated by its own hook once it has
// returned. On its way it calls the light's co-op packet function (TU1 0x825C1DC0 / disc 0x8255EF98)
// for a switch on and for a switch off without a fade, and that function is hooked too, for the one
// change of Active no other hooked call follows: the end of a fade out, in the per-tick update. Both
// hooks stating a plain switch gave Godot every switch twice (243 switches, 487 events in the played
// test), and the light event ring holds 256.
//
// So the packet hook states a light only when its call did not come from inside Light.SetAsActive on
// this thread. The switch function is the game's own and runs to its end on the thread that called
// it, so a depth counted per thread is the whole rule: inside it the switch's own statement follows,
// outside it (the fade's end, a restatement to a partner) the packet hook is the only one there is.

#ifndef REFII_CORE_LIGHT_SWITCH_SCOPE_H
#define REFII_CORE_LIGHT_SWITCH_SCOPE_H

namespace refii::lighting {

/// Held for the length of one Light.SetAsActive call on the calling thread.
class LightSwitchScope {
 public:
  LightSwitchScope() { ++Depth(); }
  ~LightSwitchScope() { --Depth(); }
  LightSwitchScope(const LightSwitchScope&) = delete;
  LightSwitchScope& operator=(const LightSwitchScope&) = delete;

  /// Whether this thread is inside a Light.SetAsActive call right now.
  static bool Inside() { return Depth() > 0; }

 private:
  static int& Depth() {
    thread_local int depth = 0;
    return depth;
  }
};

/// Whether the packet hook states the light: only outside a switch, whose own hook states it.
inline bool PacketStatesLight() { return !LightSwitchScope::Inside(); }

}  // namespace refii::lighting

#endif  // REFII_CORE_LIGHT_SWITCH_SCOPE_H
