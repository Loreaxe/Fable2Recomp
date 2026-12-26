// refii - the PC extras' levers as plain rules (pc_extras.cpp runs them): which extra an action
// names, when the world map's is refused before any Lua, and the Lua each one runs.
//
// THE WORLD MAP'S GUARDS, in the order the lever makes them.
//   1. Player one alone: the native opens the map for the local hero.
//   2. No map entered: the native is a toggle whose other half, on an open map, only pops the
//      map's mode (pc_extras.cpp's header).
//   3. Not in the Sanctuary (GameComponentSwitchManager.IsGUIActive): from there the switch goes
//      to the world, and the hub's map table is the game's own way.
//   4. Not in an online game (Network.IsInLiveGame, TU3 0x82209460 / disc 0x82209E88). The switch
//      takes another path on a client (TU3 sub_8239D5A8: with the session's +0x1C set and +0x1D
//      clear it records the reason and makes no switch call unless the network's +0x54 is set,
//      0x8239D650..0x8239D690), START asks the rule below for both players there (0x82333184..
//      0x823331A4), and the map has packets of its own. None of that was read to the end, so the
//      key stays out of an online game.
//   5. The game's own rule for going to the Sanctuary, which is where the map lives:
//      `GUI.IsFullPauseMenuDisabledForHero(hero)` (TU3 0x8254BFB0 / disc 0x8251C330, bound as a
//      one-entity test like GUI.IsSafeForWeaponLeveling: TU3 0x82553FD0 / 0x82554000 through
//      sub_82555808, disc 0x82523FB0 / 0x82523FC8 through sub_82525BE0). It is the test START
//      makes before it switches (TU3 sub_82332FB8: `bl sub_823CBEF8` 0x82333174, the switch
//      0x823331B8; disc sub_8232C0C0: `bl sub_823A9AF0` 0x8232C280, 0x8232C2CC); where it answers
//      true START opens the plain options box instead. Its body (TU3 sub_823CBFC8 / disc
//      sub_823A9BD8) answers true while the hero holds a key of `Player.DisableFullPauseMenu` (the
//      opening quests take one, so the Sanctuary and with it the map are shut until the story
//      opens them), during a cutscene, a fade or a load, with a box or a menu box up, with an
//      interaction mode up, and while the hero is knocked down, a ragdoll, posed or falling
//      (`ModeManager.HasMode` 8, 9, 32, 20: TU3 0x823CCA90..0x823CCAE0, disc 0x823AA688..
//      0x823AA6D8). It has no test for a fight: the game lets START leave one, and so does M.
//
// The byte the native tests first (`lbz r10,0xBA(game)` TU3 0x8254D0B0 / disc 0x8251D2C0) is none
// of these: it is the game object's "the world is up", cleared by its build (TU3 0x8234BF88 / disc
// 0x82344C08), set as its start ends (0x8234CB88 / 0x82345810) and cleared as its shutdown begins
// (0x8234D1B0 / 0x82345E18); 394 functions of TU3 and 389 of disc open on the same test.

#pragma once

#include <string>
#include <string_view>

namespace refii::fable3 {

enum class PcExtra { kNone, kQuickSave, kSafety, kWorldMap };

/// What `pc-extra:<verb>:<p>` names: `rest` is the text after `pc-extra:`. `player` is 0 when the
/// action names none (it must end in `:1` or `:2`); `extra` is kNone for a verb that is no extra.
struct PcExtraAsk {
  PcExtra extra = PcExtra::kNone;
  int player = 0;
  std::string_view verb;
};

constexpr PcExtraAsk ParsePcExtra(std::string_view rest) {
  PcExtraAsk ask;
  const size_t colon = rest.find(':');
  if (colon == std::string_view::npos) {
    return ask;
  }
  ask.verb = rest.substr(0, colon);
  const std::string_view player = rest.substr(colon + 1u);
  if (player != "1" && player != "2") {
    return ask;
  }
  ask.player = player == "1" ? 1 : 2;
  ask.extra = ask.verb == "quicksave" ? PcExtra::kQuickSave
              : ask.verb == "safety"  ? PcExtra::kSafety
              : ask.verb == "worldmap" ? PcExtra::kWorldMap
                                       : PcExtra::kNone;
  return ask;
}

/// Why the world map's lever does not run at all (guards 1 and 2), or kRuns.
enum class WorldMapLever { kRuns, kNotPlayerOne, kMapEntered };

constexpr WorldMapLever WorldMapLeverFor(int player, bool map_entered) {
  if (player != 1) {
    return WorldMapLever::kNotPlayerOne;
  }
  return map_entered ? WorldMapLever::kMapEntered : WorldMapLever::kRuns;
}

/// The player's hero as the game's own scripts name it: the mod core's handle when it is loaded,
/// else the local hero for player one.
inline constexpr std::string_view kPcExtraHero =
    "local h = nil "
    "if Refii and Refii.entity and Refii.player_hero then h = Refii.entity(Refii.player_hero(p)) end "
    "if h == nil and p == 1 and GetLocalHero then h = GetLocalHero() end "
    "if h == nil then return end ";

inline constexpr std::string_view kPcExtraQuickSave =
    "if IsAbleToSaveGameManually(h) then AutoSaveGame(false, true) end";

inline constexpr std::string_view kPcExtraSafety =
    "if Player.IsAvailable(h) then Player.SetSafetyMode(h, not Player.IsSafetyModeEnabled(h)) end";

/// The mark a refusal of the world map's chunk starts with: the chunk raises it as a Lua error, so
/// the lever can say why nothing opened.
inline constexpr std::string_view kWorldMapRefused = "refused: ";

/// Guards 3, 4 and 5, then the game's own open.
inline constexpr std::string_view kPcExtraWorldMap =
    "if GameComponentSwitchManager.IsGUIActive() then error('refused: in the Sanctuary, whose map table is the game\\'s way', 0) end "
    "if Network.IsInLiveGame() then error('refused: in an online game', 0) end "
    "if GUI.IsFullPauseMenuDisabledForHero(h) then error('refused: the game keeps the Sanctuary shut here', 0) end "
    "GUI.ToggleWorldMap(true, true)";

/// The Lua an extra runs for `player`; empty for kNone.
inline std::string PcExtraChunk(PcExtra extra, int player) {
  const std::string_view body = extra == PcExtra::kQuickSave ? kPcExtraQuickSave
                                : extra == PcExtra::kSafety  ? kPcExtraSafety
                                : extra == PcExtra::kWorldMap ? kPcExtraWorldMap
                                                              : std::string_view();
  if (body.empty()) {
    return std::string();
  }
  return "local p = " + std::to_string(player) + " " + std::string(kPcExtraHero) + std::string(body);
}

/// The reason in a world map chunk's Lua error when the chunk itself refused, else empty (a real
/// error: a missing native, a raise inside the game's own call).
constexpr std::string_view WorldMapRefusalIn(std::string_view error) {
  const size_t at = error.find(kWorldMapRefused);
  return at == std::string_view::npos ? std::string_view() : error.substr(at + kWorldMapRefused.size());
}

}  // namespace refii::fable3
