#pragma once

// refii — WHICH SHOP A LOADED TRADER IS (hooks/trader_shop_restore.cpp; #221). No guest memory here, so
// tools/tests/trader_shop_rule_test.cpp runs it alone.
//
// A travelling trader's ShopComponent lists several shops (ShopDataList: 46 or 7 entries), each with its own
// label (GUI_String) and stock (StockItems). The game picks one at random whenever the trader is built and
// never saves which, but it does save the stock, so after a load the label is of another shop than the goods.
// The goods say which shop it was: the entry that stocks the most of the records the trader holds.

#include <cstddef>
#include <cstdint>
#include <unordered_set>
#include <vector>

namespace refii::trader {

struct ShopEntry {
  uint32_t record = 0u;          // the ShopDataList entry
  std::vector<uint32_t> stocks;  // the item records its StockItems name (a record may be listed twice)
};

/// How many different held records the entry stocks.
inline size_t Stocked(const ShopEntry& entry, const std::unordered_set<uint32_t>& held) {
  std::unordered_set<uint32_t> seen;
  for (const uint32_t item : entry.stocks) {
    if (item != 0u && held.count(item) != 0u) {
      seen.insert(item);
    }
  }
  return seen.size();
}

/// The entry the held goods came from: the one that stocks the most of them. `current` (the entry the game just
/// picked) stays when no entry stocks any, and when none beats it.
inline uint32_t ShopOfStock(uint32_t current, const std::vector<ShopEntry>& entries,
                            const std::unordered_set<uint32_t>& held) {
  size_t best = 0u;
  for (const ShopEntry& entry : entries) {
    if (entry.record == current) {
      best = Stocked(entry, held);
      break;
    }
  }
  uint32_t shop = current;
  for (const ShopEntry& entry : entries) {
    const size_t stocked = Stocked(entry, held);
    if (stocked > best) {
      best = stocked;
      shop = entry.record;
    }
  }
  return shop;
}

}  // namespace refii::trader
