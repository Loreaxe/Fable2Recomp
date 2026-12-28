// c++ -std=c++20 -I Fable2/src/vfs/include tools/tests/trader_shop_rule_test.cpp && ./a.out
// Which shop a loaded trader is, by its goods (core/trader_shop_rule.h, #221).
#include "core/trader_shop_rule.h"

#include <cstdio>

using refii::trader::ShopEntry;
using refii::trader::ShopOfStock;

namespace {

int failed = 0;

void Check(uint32_t got, uint32_t want, const char* what) {
  if (got != want) {
    std::printf("FAIL %s: %u, wanted %u\n", what, got, want);
    ++failed;
  }
}

}  // namespace

int main() {
  enum : uint32_t { kClothing = 1, kCleavers, kRifles, kDyes, kAccessories };
  const std::vector<ShopEntry> shops = {
      {kClothing, {10, 11, 12}},
      {kCleavers, {20, 20, 21, 22, 0}},
      {kRifles, {30, 31, 32}},
      {kDyes, {40, 41, 42, 43}},
      {kAccessories, {40, 41, 50}},
  };
  // The two traders of the report.
  Check(ShopOfStock(kClothing, shops, {20, 21, 22}), kCleavers, "cleavers under a clothing label");
  Check(ShopOfStock(kClothing, shops, {30, 31, 32}), kRifles, "rifles under a clothing label");
  // The pick was right, or nothing says otherwise.
  Check(ShopOfStock(kCleavers, shops, {20}), kCleavers, "the right pick stays");
  Check(ShopOfStock(kClothing, shops, {}), kClothing, "no goods");
  Check(ShopOfStock(kClothing, shops, {99}), kClothing, "goods of no shop");
  Check(ShopOfStock(kClothing, shops, {0}), kClothing, "an entry without an item matches nothing");
  Check(ShopOfStock(kClothing, {}, {20}), kClothing, "no shops");
  // Goods two shops share do not move a pick that stocks as many; one of its own does.
  Check(ShopOfStock(kAccessories, shops, {40, 41}), kAccessories, "a tie keeps the pick");
  Check(ShopOfStock(kDyes, shops, {40, 41}), kDyes, "a tie keeps the pick, the other way");
  Check(ShopOfStock(kAccessories, shops, {40, 41, 42}), kDyes, "one more dye");
  // Something the hero sold to the trader, and a record listed twice, do not outvote its stock.
  Check(ShopOfStock(kRifles, shops, {21, 22, 30}), kCleavers, "one rifle sold to a cleaver trader");
  Check(ShopOfStock(kRifles, shops, {20, 30, 31}), kRifles, "a record listed twice counts once");
  std::printf(failed == 0 ? "ok\n" : "%d failed\n", failed);
  return failed == 0 ? 0 : 1;
}
