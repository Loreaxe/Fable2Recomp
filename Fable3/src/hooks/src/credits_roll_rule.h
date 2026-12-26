// refii - the credits roll's arithmetic, as the game's own init and update make it
// (end_screen_hooks.cpp keeps the rows with it, since the roll has no document to keep them in).
//
// THE INIT, TU3 sub_82B74BA8 / disc sub_82B3F980 (the same 233 instructions, mnemonic for mnemonic;
// only addresses and one object offset differ). Past the `GUI_CREDITS` table's null test (`beq`
// 0x82B74BF8 / 0x82B3F9D0, which leaves the whole init when the table is missing):
//   y = 360 (`lfs f31` 0x82B74D28, flt_82072040 / disc 0x82B3FB00, flt_820712EC);
//   step = 768 x 1/24 (`fmuls f29,f0,f13` 0x82B74D3C: flt_832E2764 x flt_82073E9C / disc 0x82B3FB14:
//   flt_832A1CC8 x flt_82073D7C), which is 32 exactly in single precision;
//   rows 0..23 (`cmplwi r30,24` 0x82B74E88): SetPosition(row, 0, y, -1) (0x82B74E78; x flt_8206C918,
//   z flt_82070520 / disc flt_8206C95C, flt_82070544), then y -= step (`fsubs f31,f31,f29` 0x82B74E80);
//   the line index +0x14 = 0 (0x82B74E90); the logo's y +0x8C = -664 (`stfs f2,0x8C(r21)` 0x82B74EF8,
//   flt_82074678 / disc flt_82074548) and SetPosition(logo, 0, -664, -1) (0x82B74F10).
// So row i starts at 360 - 32 i: the first at the bottom edge, the last at -376.
//
// THE UPDATE, TU3 sub_82B74F98 / disc sub_82B3FD70 (the same 123 instructions), with d = `*(GUI+0xA8)`
// x 30 (flt_8206EB64, `fmuls f30,f13,f0` 0x82B74FE8): each row's y += d (`fadds` 0x82B75020); a row not
// below 360 (`fcmpu` / `blt` 0x82B75028..0x82B7502C) drops by 768 (`fsubs` 0x82B7503C) and takes the
// next line; the logo moves once the index has reached the line count (`cmplw` / `blt`
// 0x82B75120..0x82B75124) and the roll ends once it has reached the count plus 24
// (`addi r6,r10,24` / `cmplw` / `blt` 0x82B75160..0x82B75168).

#pragma once

#include <cstdint>

namespace refii::fable3 {

inline constexpr int kCreditsRows = 24;
inline constexpr float kCreditsRollTop = 360.0f;
inline constexpr float kCreditsRollSpan = 768.0f;
inline constexpr float kCreditsLogoStart = -664.0f;
/// Design units a second: the update's 30 times the frame's seconds.
inline constexpr float kCreditsRollSpeed = 30.0f;

/// The y the init gives row `row`: 360, then down by the span over the rows, subtracted once a row as
/// the init's loop does.
constexpr float CreditsRowSeed(int row) {
  const float step = kCreditsRollSpan * (1.0f / static_cast<float>(kCreditsRows));
  float y = kCreditsRollTop;
  for (int i = 0; i < row; ++i) {
    y -= step;
  }
  return y;
}

/// One row's update by `d`: its new y, and whether it passed the bottom edge and so takes the next line.
struct CreditsRowStep {
  float y;
  bool takes_line;
};

constexpr CreditsRowStep StepCreditsRow(float y, float d) {
  const float moved = y + d;
  return moved < kCreditsRollTop ? CreditsRowStep{moved, false} : CreditsRowStep{moved - kCreditsRollSpan, true};
}

/// Whether the logo sheet moves: every line has been taken.
constexpr bool CreditsLogoRolls(uint32_t index, uint32_t lines) { return index >= lines; }

/// Whether the roll ends: every row has taken an empty line after the last one.
constexpr bool CreditsRollEnds(uint32_t index, uint32_t lines) {
  return index >= lines + static_cast<uint32_t>(kCreditsRows);
}

}  // namespace refii::fable3
