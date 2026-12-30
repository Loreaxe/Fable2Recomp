// refii — A LOADED TRADER KEEPS THE SHOP ITS GOODS CAME FROM (#221). A bug of the original game.
//
// The game's calls, read in the binary (TU1 / disc). CECShop is component 124, on the trader itself:
//
//   PICK      CECShop_vf8 0x829695D8 / 0x828E5CC0 (r3 the shop, r4 its ShopComponent record), run each time the
//             entity is built, a load included: a random entry of ShopDataList (the game's generator, 829697AC..
//             829697D0), handed to READ.
//   READ      sub_82969850 / sub_828E5F38 (r3 the shop, r4 a ref {record, cached entry}): the ref into +0x1C / +0x20,
//             Type +0x18, the price numbers +0x24..+0x6C, HawkingDialogueList pushed onto the string vector at +0x78
//             (begin +0x7C, end +0x80), GUI_String into +0x74, the label the world icon shows (sub_827DA778
//             827DA8B4 `addi r4,r3,0x74`).
//   SAVE      CECShop_vf9 0x8296A920 / 0x828E7008: DayHeroLeftRegion, DayHeroLastUsed (+0x10), ShopWealthOffset and
//             StockedZeroRestockPeriodItems. Not the entry. The goods are saved by the inventory (component 13).
//   STOCK     sub_8296D800, when the shop is opened: +0x10 == -1 (never opened) fills from the entry's StockItems
//             (sub_82969C08); a later day tops up from them too, so a trader with the wrong entry also mixes in
//             another shop's goods.
//   POST-LOAD CECShop_vf12 0x8296A1F0 / 0x828E68D8: run by sub_8238D7A0 for every component once all of the entity's
//             components are built and read. The inventory is whole and nobody has seen the label yet.
//
// So after POST-LOAD, a shop that has been stocked and has more than one entry to be is READ again with the entry its
// goods came from (core/trader_shop_rule.h). Only the four travelling-trader records have more than one entry; every
// other shop returns at the count. Nothing is added to the save, so traders in older saves are put right as well.

#include <cstdint>
#include <unordered_set>
#include <vector>

#include "core/rex_log.h"

#include "core/coop_hero_seed_rule.h"
#include "core/entity_component.h"
#include "core/guest_build.h"
#include "core/refii_mod.h"
#include "core/trader_shop_rule.h"
#include "hooks/ppc_externs.h"
#include "vfs_hooks_private.h"

PPC_EXTERN_FUNC(__imp__rex_CECShop_PostLoad);
PPC_EXTERN_FUNC(rex_CECShop_ReadShopData);
PPC_EXTERN_FUNC(rex_GDBEntry_ListFields);
PPC_EXTERN_FUNC(rex_GDBManager_FindEntryByHash);
PPC_EXTERN_FUNC(rex_lhCharString_Dtor);
PPC_EXTERN_FUNC(rex_lh_free);

namespace {

using refii::coopseed::Fnv1;
using refii::guest::Address;
using refii::mods::LoadU32;
using refii::mods::StoreU32;

constexpr uint32_t kInventory = 13u;
constexpr uint32_t kGdbManager = 0x83496DA0u;            // disc 0x83496BD0
constexpr uint32_t kFindPropWalkParents = 0x821E5A08u;  // disc 0x821E55C8
constexpr uint32_t kNeverStocked = 0xFFFFFFFFu;

bool Plausible(uint32_t at) { return at >= 0x10000u && at < 0xE0000000u; }

/// The database entry of a record hash, 0 for none.
uint32_t Entry(const PPCContext& ctx, uint8_t* base, uint32_t record) {
  if (record == 0u) {
    return 0u;
  }
  PPCContext work = refii::mods::Frame(ctx);
  work.r3.u64 = LoadU32(base, Address(kGdbManager));
  work.r4.u64 = record;
  rex_GDBManager_FindEntryByHash(work, base);
  return work.r3.u32;
}

/// An entry's field, its own or a parent's (r3 the entry, r4 the name's hash, r5 where the type goes): the value, a
/// record hash for the fields read here; 0 when it has none.
uint32_t Field(const PPCContext& ctx, uint8_t* base, uint32_t entry, uint32_t name) {
  if (!Plausible(entry)) {
    return 0u;
  }
  PPCContext work = refii::mods::Frame(ctx);
  work.r3.u64 = entry;
  work.r4.u64 = name;
  work.r5.u64 = work.r1.u32 + 0x100u;
  if (!refii::mods::CallGuest(work, base, Address(kFindPropWalkParents)) || !Plausible(work.r3.u32)) {
    return 0u;
  }
  return LoadU32(base, work.r3.u32);
}

/// The values of a list record as the game walks one (sub_82A00990 / sub_829FBC40: r3 {array, count, position} out,
/// r4 the entry; 12-byte elements {type, name, where the value is}; the array is the caller's to free).
std::vector<uint32_t> List(const PPCContext& ctx, uint8_t* base, uint32_t entry) {
  std::vector<uint32_t> values;
  if (!Plausible(entry)) {
    return values;
  }
  PPCContext work = refii::mods::Frame(ctx);
  const uint32_t list = work.r1.u32 + 0x100u;
  work.r3.u64 = list;
  work.r4.u64 = entry;
  rex_GDBEntry_ListFields(work, base);
  const uint32_t array = LoadU32(base, list);
  const uint32_t count = LoadU32(base, list + 4u);
  if (!Plausible(array)) {
    return values;
  }
  for (uint32_t i = 0u; i < count; ++i) {
    const uint32_t value = LoadU32(base, array + 12u * i + 8u);
    if (Plausible(value)) {
      values.push_back(LoadU32(base, value));
    }
  }
  PPCContext free = refii::mods::Frame(ctx);
  free.r3.u64 = array;
  rex_lh_free(free, base);
  return values;
}

/// The items an entry stocks. A StockItems element is an item's own record or a group with a StockItems of its own
/// (StockItemDataGroup), as sub_82969C08 reads them.
std::vector<uint32_t> Stocks(const PPCContext& ctx, uint8_t* base, uint32_t shop_entry) {
  constexpr uint32_t kStockItems = Fnv1("StockItems");
  constexpr uint32_t kItem = Fnv1("Item");
  std::vector<uint32_t> items;
  const uint32_t stock = Entry(ctx, base, Field(ctx, base, shop_entry, kStockItems));
  for (const uint32_t element : List(ctx, base, stock)) {
    const uint32_t entry = Entry(ctx, base, element);
    const uint32_t group = Field(ctx, base, entry, kStockItems);
    if (group == 0u) {
      items.push_back(Field(ctx, base, entry, kItem));
      continue;
    }
    for (const uint32_t grouped : List(ctx, base, Entry(ctx, base, group))) {
      items.push_back(Field(ctx, base, Entry(ctx, base, grouped), kItem));
    }
  }
  return items;
}

/// The records the entity's inventory holds: the list at +0x10 (its head), node {next, prev, item}, record item+4.
std::unordered_set<uint32_t> Held(uint8_t* base, uint32_t entity) {
  std::unordered_set<uint32_t> held;
  const uint32_t inventory = refii::fable2::EntityComponentAt(base, entity, kInventory);
  const uint32_t head = inventory != 0u ? LoadU32(base, inventory + 0x10u) : 0u;
  uint32_t node = Plausible(head) ? LoadU32(base, head) : 0u;
  for (uint32_t hops = 0u; hops < 4096u && Plausible(node) && node != head; ++hops) {
    const uint32_t item = LoadU32(base, node + 8u);
    if (Plausible(item)) {
      held.insert(LoadU32(base, item + 4u));
    }
    node = LoadU32(base, node);
  }
  return held;
}

void KeepShopOfStock(const PPCContext& ctx, uint8_t* base, uint32_t shop) {
  const uint32_t entity = Plausible(shop) ? LoadU32(base, shop + 4u) : 0u;
  const uint32_t current = entity != 0u ? LoadU32(base, shop + 0x1Cu) : 0u;
  if (!Plausible(entity) || current == 0u || LoadU32(base, shop + 0x10u) == kNeverStocked) {
    return;
  }
  const uint32_t component =
      Entry(ctx, base, Field(ctx, base, Entry(ctx, base, LoadU32(base, entity + 0x1Cu)), Fnv1("ShopComponent")));
  const std::vector<uint32_t> shops =
      List(ctx, base, Entry(ctx, base, Field(ctx, base, component, Fnv1("ShopDataList"))));
  if (shops.size() < 2u) {
    return;
  }
  const std::unordered_set<uint32_t> held = Held(base, entity);
  if (held.empty()) {
    return;
  }
  std::vector<refii::trader::ShopEntry> entries;
  entries.reserve(shops.size());
  for (const uint32_t record : shops) {
    entries.push_back({record, Stocks(ctx, base, Entry(ctx, base, record))});
  }
  const uint32_t kept = refii::trader::ShopOfStock(current, entries, held);
  if (kept == current) {
    return;
  }
  // READ pushes the hawking lines after the ones there: the picked entry's go first.
  const uint32_t lines = LoadU32(base, shop + 0x7Cu);
  const uint32_t lines_end = LoadU32(base, shop + 0x80u);
  if (Plausible(lines)) {
    for (uint32_t line = lines; line < lines_end; line += 4u) {
      PPCContext drop = refii::mods::Frame(ctx);
      drop.r3.u64 = line;
      rex_lhCharString_Dtor(drop, base);
    }
    StoreU32(base, shop + 0x80u, lines);
  }
  PPCContext read = refii::mods::Frame(ctx);
  const uint32_t ref = read.r1.u32 + 0x100u;
  StoreU32(base, ref, kept);
  StoreU32(base, ref + 4u, 0u);
  read.r3.u64 = shop;
  read.r4.u64 = ref;
  rex_CECShop_ReadShopData(read, base);
  REXLOG_INFO("Refii shop: loaded trader {:08X} is shop {:08X} by its goods, not {:08X}", entity, kept, current);
}

}  // namespace

REX_EXTERN(rex_CECShop_PostLoad) {
  REX_FUNC_PROLOGUE();
  const uint32_t shop = ctx.r3.u32;
  __imp__rex_CECShop_PostLoad(ctx, base);
  KeepShopOfStock(ctx, base, shop);
}
