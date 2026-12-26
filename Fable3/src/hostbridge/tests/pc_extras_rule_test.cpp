// refii - the PC extras' levers (Fable3/src/hooks/src/pc_extras_rule.h): which extra an action
// names, when the world map's lever is refused before any Lua, the order of the guards in the Lua
// it runs, and how a refusal raised by that Lua is told from a real error.
// Header-only, no guest. Exits non-zero on the first difference.

#include <cstdio>
#include <string>
#include <string_view>

#include "pc_extras_rule.h"

using namespace refii::fable3;

namespace {

// The action's two fields.
static_assert(ParsePcExtra("worldmap:1").extra == PcExtra::kWorldMap && ParsePcExtra("worldmap:1").player == 1);
static_assert(ParsePcExtra("quicksave:2").extra == PcExtra::kQuickSave && ParsePcExtra("quicksave:2").player == 2);
static_assert(ParsePcExtra("safety:1").extra == PcExtra::kSafety && ParsePcExtra("safety:1").verb == "safety");
// No player: nothing after the verb, a third player, or text after the number.
static_assert(ParsePcExtra("worldmap").player == 0 && ParsePcExtra("worldmap:").player == 0);
static_assert(ParsePcExtra("worldmap:3").player == 0 && ParsePcExtra("worldmap:0").player == 0);
static_assert(ParsePcExtra("worldmap:1:close").player == 0 && ParsePcExtra("worldmap:12").player == 0);
// A verb that is no extra keeps its player, so the lever can say which of the two is wrong.
static_assert(ParsePcExtra("map:1").extra == PcExtra::kNone && ParsePcExtra("map:1").player == 1);
static_assert(ParsePcExtra("WorldMap:1").extra == PcExtra::kNone && ParsePcExtra(":1").extra == PcExtra::kNone);

// The world map's lever before any Lua: player one's alone, and never with a map entered.
static_assert(WorldMapLeverFor(1, false) == WorldMapLever::kRuns);
static_assert(WorldMapLeverFor(2, false) == WorldMapLever::kNotPlayerOne);
static_assert(WorldMapLeverFor(1, true) == WorldMapLever::kMapEntered);
static_assert(WorldMapLeverFor(2, true) == WorldMapLever::kNotPlayerOne);

// A refusal the chunk raised, with or without Lua's position before it; anything else is an error.
static_assert(WorldMapRefusalIn("refused: in an online game") == "in an online game");
static_assert(WorldMapRefusalIn("refii/pc_extras:1: refused: in an online game") == "in an online game");
static_assert(WorldMapRefusalIn("attempt to call field 'IsFullPauseMenuDisabledForHero' (a nil value)").empty());
static_assert(WorldMapRefusalIn("").empty() && WorldMapRefusalIn("no game VM").empty());

int g_failed = 0;

void Check(bool ok, const char* what) {
  if (!ok) {
    std::printf("pc_extras_rule: FAILED %s\n", what);
    ++g_failed;
  }
}

size_t Count(std::string_view text, std::string_view part) {
  size_t count = 0u;
  for (size_t at = text.find(part); at != std::string_view::npos; at = text.find(part, at + part.size())) {
    ++count;
  }
  return count;
}

}  // namespace

int main() {
  const std::string map = PcExtraChunk(PcExtra::kWorldMap, 1);
  const size_t hero = map.find("if h == nil then return end");
  const size_t sanctuary = map.find("if GameComponentSwitchManager.IsGUIActive() then error(");
  const size_t online = map.find("if Network.IsInLiveGame() then error(");
  const size_t pause_rule = map.find("if GUI.IsFullPauseMenuDisabledForHero(h) then error(");
  const size_t open = map.find("GUI.ToggleWorldMap(true, true)");
  Check(map.rfind("local p = 1 ", 0) == 0, "the world map's chunk names player one");
  Check(hero != std::string::npos && sanctuary != std::string::npos && online != std::string::npos &&
            pause_rule != std::string::npos && open != std::string::npos,
        "the world map's chunk holds the hero, the three guards and the open");
  Check(hero < sanctuary && sanctuary < online && online < pause_rule && pause_rule < open,
        "every guard stands before the open, the hero before the guards");
  // The toggle is called once, as an open from the world, and it is the chunk's last word: nothing
  // after it can undo a guard.
  Check(Count(map, "GUI.ToggleWorldMap(") == 1u, "one call of the toggle");
  Check(map.size() >= 30u && map.compare(map.size() - 30u, 30u, "GUI.ToggleWorldMap(true, true)") == 0,
        "the open is the last statement");
  // Each guard refuses by an error the lever reads as a refusal, raised without a position.
  Check(Count(map, "then error('refused: ") == 3u && Count(map, ", 0) end") == 3u, "three refusals, each with level 0");
  Check(Count(map, "error(") == 3u, "no other error is raised");

  // The other two extras are untouched by the map's guards, and carry their player.
  const std::string save = PcExtraChunk(PcExtra::kQuickSave, 2);
  const std::string safety = PcExtraChunk(PcExtra::kSafety, 2);
  Check(save.rfind("local p = 2 ", 0) == 0 && safety.rfind("local p = 2 ", 0) == 0, "the player of the other extras");
  Check(save.find("if IsAbleToSaveGameManually(h) then AutoSaveGame(false, true) end") != std::string::npos,
        "the quicksave");
  Check(safety.find("Player.SetSafetyMode(h, not Player.IsSafetyModeEnabled(h))") != std::string::npos, "the safety toggle");
  Check(Count(save, "ToggleWorldMap") == 0u && Count(safety, "ToggleWorldMap") == 0u && Count(save, "error(") == 0u,
        "no map call in the other extras");
  Check(PcExtraChunk(PcExtra::kNone, 1).empty(), "no chunk for no extra");

  if (g_failed != 0) {
    return 1;
  }
  std::puts("pc_extras_rule: ok");
  return 0;
}
