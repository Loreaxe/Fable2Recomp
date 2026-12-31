// refii - the loader's guest side, the same for Fable 2 and Fable 3 (core/loader.h).
//
// Both games open a resource by hash in two steps: the file of the hash is looked up, and
// OpenInternal(file, offset, size, out, ..) makes a request of it. The place is between the two. The game
// has found its file, so what it does not know stays unknown and what a mod replaced is replaced, and the
// file's own GetSize says how long it must be. When Godot has the bytes, OpenInternal is given a memory
// file of the game's own class instead, holding just that range. The game makes the finished request it
// always makes for such a file; the file goes when the last request on it is released.
//
// THE GUEST'S MEMORY. Objects are made, counted and released by the game's own functions. By address:
//   - the two tables' entries GetSize and Release are read, as the game's own virtual calls read them;
//   - the memory file's buffer is read at +12: the game's getter only copies that word out, and would
//     need a slot of guest memory to do it;
//   - the bytes are written into that buffer, which the game allocated for them and nobody else knows yet;
//   - the caller's `out` holds the new file for a moment: OpenInternal sets it to 0 before anything else.

#pragma once

#include <cstdint>
#include <cstring>
#include <mutex>
#include <unordered_map>

#include "core/guest_address.h"
#include "core/loader.h"
#include "core/rex_ppc.h"

namespace refii::loader {

struct Game {
  PPCFunc* open_internal;       // (file, offset, size, out, ..): 1 and a request in `out`, or 0
  PPCFunc* create_memory_file;  // (out, size, id): a file with a buffer of its own, one reference held
  uint32_t size_slot;           // a file's GetSize, in the table of its class
  uint32_t held_limit;          // bytes the game may hold of what it was given
};

inline constexpr uint32_t kToTheEnd = 0xFFFFFFFFu;
inline constexpr uint32_t kReleaseSlot = 2u;
inline constexpr uint32_t kMemoryFileBuffer = 12u;

/// Not kept: the game may ask before the host has stated the setting.
inline bool IsOn() { return refii_loader_on() != 0; }

/// Stands for one open by hash. The OpenInternal it makes is known by the same `out`.
class OpenByHash {
 public:
  OpenByHash(uint32_t hash, uint32_t out) : outer_(current_), hash_(hash), out_(out) { current_ = this; }
  ~OpenByHash() { current_ = outer_; }
  OpenByHash(const OpenByHash&) = delete;
  OpenByHash& operator=(const OpenByHash&) = delete;

  /// The hash whose request is to be written to `out`, once; 0 for any other open.
  static uint32_t TakeHash(uint32_t out) {
    if (current_ == nullptr || out == 0u || current_->out_ != out) {
      return 0u;
    }
    const uint32_t hash = current_->hash_;
    current_->hash_ = 0u;
    return hash;
  }

 private:
  inline static thread_local OpenByHash* current_ = nullptr;
  OpenByHash* const outer_;
  uint32_t hash_;
  const uint32_t out_;
};

namespace detail {

inline uint32_t Load(uint8_t* base, uint32_t address) {
  uint32_t value = 0;
  std::memcpy(&value, GuestAt(base, address), sizeof(value));
  return __builtin_bswap32(value);
}

/// The table of recompiled functions is long and in no order a search could use; few are asked for here.
inline PPCFunc* Resolved(uint32_t address) {
  static std::mutex mutex;
  static std::unordered_map<uint32_t, PPCFunc*> known;
  const std::scoped_lock lock(mutex);
  const auto [entry, fresh] = known.try_emplace(address, nullptr);
  if (fresh && address != 0u) {
    for (const PPCFuncMapping* mapping = kPPCFuncMappings; mapping->address != 0u; ++mapping) {
      if (static_cast<uint32_t>(mapping->address) == address) {
        entry->second = mapping->host;
        break;
      }
    }
  }
  return entry->second;
}

/// The game's own virtual call `object->table[slot](object)`; false when the function is not known.
inline bool CallSlot(const PPCContext& from, uint8_t* base, uint32_t object, uint32_t slot, uint32_t& result) {
  const uint32_t address = Load(base, Load(base, object) + slot * 4u);
  PPCFunc* const function = Resolved(address);
  if (function == nullptr) {
    return false;
  }
  PPCContext call = from;
  call.r3.u64 = object;
  call.ctr.u64 = address;
  function(call, base);
  result = call.r3.u32;
  return true;
}

inline void Release(const PPCContext& from, uint8_t* base, uint32_t object) {
  uint32_t ignored = 0;
  CallSlot(from, base, object, kReleaseSlot, ignored);
}

/// A memory file with the range `taken` holds, one reference held; 0 when the game had no memory for it.
inline uint32_t MakeFile(const PPCContext& from, uint8_t* base, const Game& game, uint32_t out, uint32_t hash,
                         uint32_t size, void* taken) {
  PPCContext call = from;
  call.r3.u64 = out;
  call.r4.u64 = size;
  call.r5.u64 = hash;
  game.create_memory_file(call, base);
  const uint32_t file = Load(base, out);
  const uint32_t buffer = file != 0u ? Load(base, file + kMemoryFileBuffer) : 0u;
  if (refii_loader_fill(taken, buffer != 0u ? GuestAt(base, buffer) : nullptr) != 0) {
    refii_loader_given(file, size);
    return file;
  }
  if (file != 0u) {
    Release(from, base, file);
  }
  return 0u;
}

}  // namespace detail

/// OpenInternal, with Godot's bytes where Godot has them and as the game wrote it everywhere else.
inline void OpenFile(PPCContext& ctx, uint8_t* base, const Game& game) {
  const uint32_t file = ctx.r3.u32;
  const uint32_t offset = ctx.r4.u32;
  const uint32_t out = ctx.r6.u32;
  const uint32_t hash = IsOn() ? OpenByHash::TakeHash(out) : 0u;
  uint32_t size = ctx.r5.u32;
  uint32_t whole = 0;
  if (hash == 0u || file == 0u || !detail::CallSlot(ctx, base, file, game.size_slot, whole)) {
    game.open_internal(ctx, base);
    return;
  }
  if (size == kToTheEnd && offset == 0u) {
    size = whole;  // as OpenInternal does; from any other offset it asks for more than there is
  }

  void* const taken = refii_loader_take(hash, offset, size, whole, game.held_limit);
  const uint32_t ours = taken != nullptr ? detail::MakeFile(ctx, base, game, out, hash, size, taken) : 0u;
  if (ours == 0u) {
    game.open_internal(ctx, base);
    return;
  }
  const PPCContext entry = ctx;
  ctx.r3.u64 = ours;
  ctx.r4.u64 = 0u;
  ctx.r5.u64 = size;
  game.open_internal(ctx, base);
  detail::Release(entry, base, ours);
}

/// A memory file's destructor runs, whoever's file it is.
inline void MemoryFileEnds(uint32_t file) {
  if (IsOn()) {
    refii_loader_released(file);
  }
}

}  // namespace refii::loader
