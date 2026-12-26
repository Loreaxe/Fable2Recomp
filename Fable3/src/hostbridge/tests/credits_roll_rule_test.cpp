// refii - the credits roll's arithmetic (Fable3/src/hooks/src/credits_roll_rule.h) against the
// values the game's own init and update give, read from both builds' images.
// Header-only, no guest. Exits non-zero on the first difference.

#include <cstdint>
#include <cstdio>

#include "credits_roll_rule.h"

using namespace refii::fable3;

namespace {

// The init: 24 rows from 360 down in steps of 32 (768 x the single 1/24, 0x3D2AAAAB, is 32 exactly),
// the first at the bottom edge and the last at -376; the logo sheet waits at -664.
static_assert(kCreditsRows == 24);
static_assert(CreditsRowSeed(0) == 360.0f && CreditsRowSeed(1) == 328.0f && CreditsRowSeed(23) == -376.0f);
static_assert(kCreditsRollSpan * (1.0f / 24.0f) == 32.0f);
static_assert(kCreditsLogoStart == -664.0f && kCreditsRollSpeed == 30.0f);

// The update: a row below the bottom edge only moves; one that reaches it drops by the span and takes
// a line. The test is "not below 360", so a row exactly on the edge takes its line.
static_assert(StepCreditsRow(100.0f, 1.0f).y == 101.0f && !StepCreditsRow(100.0f, 1.0f).takes_line);
static_assert(StepCreditsRow(359.0f, 0.5f).y == 359.5f && !StepCreditsRow(359.0f, 0.5f).takes_line);
static_assert(StepCreditsRow(359.0f, 1.0f).y == -408.0f && StepCreditsRow(359.0f, 1.0f).takes_line);
static_assert(StepCreditsRow(360.0f, 0.0f).y == -408.0f && StepCreditsRow(360.0f, 0.0f).takes_line);
static_assert(StepCreditsRow(359.5f, 1.0f).y == -407.5f);

// The logo moves once every line is taken; the roll ends 24 lines later, when every row has taken an
// empty one. With no line at all the logo moves at once and the roll ends after one screenful.
static_assert(!CreditsLogoRolls(9u, 10u) && CreditsLogoRolls(10u, 10u) && CreditsLogoRolls(11u, 10u));
static_assert(!CreditsRollEnds(33u, 10u) && CreditsRollEnds(34u, 10u));
static_assert(CreditsLogoRolls(0u, 0u) && !CreditsRollEnds(23u, 0u) && CreditsRollEnds(24u, 0u));

int g_failed = 0;

void Check(bool ok, const char* what) {
  if (!ok) {
    std::printf("credits_roll_rule: FAILED %s\n", what);
    ++g_failed;
  }
}

}  // namespace

int main() {
  // Every seed, by the closed form.
  for (int row = 0; row < kCreditsRows; ++row) {
    Check(CreditsRowSeed(row) == 360.0f - 32.0f * static_cast<float>(row), "a row's seed is 360 - 32 x row");
  }

  // A whole roll of 10 lines at 30 frames a second (d = 1 unit a frame), as the update runs it:
  // rows in order, each row that reaches the edge takes the next line.
  constexpr uint32_t kLines = 10u;
  float rows[kCreditsRows];
  for (int row = 0; row < kCreditsRows; ++row) {
    rows[row] = CreditsRowSeed(row);
  }
  uint32_t index = 0u;
  int taken_by[kCreditsRows + static_cast<int>(kLines)];
  int frames = 0;
  int logo_frames = 0;
  int first_logo_frame = -1;
  bool ordered = true;
  bool spaced = true;
  while (!CreditsRollEnds(index, kLines) && frames < 100000) {
    ++frames;
    for (int row = 0; row < kCreditsRows; ++row) {
      const CreditsRowStep step = StepCreditsRow(rows[row], 1.0f);
      if (step.takes_line) {
        if (index < static_cast<uint32_t>(kCreditsRows) + kLines) {
          taken_by[index] = row;
        }
        ++index;
      }
      rows[row] = step.y;
    }
    // The rows keep the init's spacing for the whole roll: 32 apart round the 768 loop.
    for (int row = 0; row + 1 < kCreditsRows; ++row) {
      float gap = rows[row] - rows[row + 1];
      if (gap < 0.0f) {
        gap += kCreditsRollSpan;
      }
      spaced = spaced && gap == 32.0f;
    }
    if (CreditsLogoRolls(index, kLines)) {
      ++logo_frames;
      if (first_logo_frame < 0) {
        first_logo_frame = frames;
      }
    }
  }
  for (uint32_t line = 0u; line < static_cast<uint32_t>(kCreditsRows) + kLines; ++line) {
    ordered = ordered && taken_by[line] == static_cast<int>(line % static_cast<uint32_t>(kCreditsRows));
  }
  Check(index == kLines + static_cast<uint32_t>(kCreditsRows), "the roll ends at the line count plus 24");
  Check(ordered, "line n goes to row n mod 24: the first line to the first row");
  Check(spaced, "the rows stay 32 apart for the whole roll");
  // Row 0 sits on the edge and takes line 0 on the first frame; row n reaches the edge on frame 32 n,
  // and a row comes round again 768 frames after its take. So take k (from 1) falls on frame 32 k, and
  // the last one (take 33, by row 9 on its second pass) on frame 33 x 32.
  Check(frames == 33 * 32, "a roll of N lines lasts (N + 23) x 32 frames at one unit a frame");
  Check(first_logo_frame == 9 * 32, "the logo starts on the frame the last line is taken");
  Check(logo_frames == frames - first_logo_frame + 1, "the logo moves on every frame from there");

  if (g_failed != 0) {
    return 1;
  }
  std::puts("credits_roll_rule: ok");
  return 0;
}
