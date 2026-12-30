// refii — sparse Modern lighting & weather event streams (core/payload_bridge.h).
// Mutex-protected with atomic pending counts so idle frames drain in O(1) without acquiring a lock.
// Lights: the newest state of every light waits, however long the host does not read. A region load
// states several hundred lights before the host reads the first. Snow: a ring of the last pushes, where
// the oldest un-drained entry is overwritten.

#include <algorithm>
#include <array>
#include <atomic>
#include <cstdint>
#include <iterator>
#include <list>
#include <mutex>
#include <unordered_map>

#include "core/payload_bridge.h"

namespace {

constexpr uint32_t kMaxSnowEvents = 8u;

template <typename T, uint32_t Capacity>
struct EventRing {
  std::mutex lock;
  std::array<T, Capacity> items{};
  uint32_t head = 0u;
  uint32_t count = 0u;
  std::atomic<uint32_t> pending{0u};

  void Push(const T& item) {
    std::lock_guard<std::mutex> guard(lock);
    const uint32_t tail = (head + count) % Capacity;
    items[tail] = item;
    if (count < Capacity) {
      ++count;
    } else {
      head = (head + 1u) % Capacity;
    }
    pending.store(count, std::memory_order_release);
  }

  uint32_t Drain(T* out, uint32_t max_items) {
    if (out == nullptr || max_items == 0u || pending.load(std::memory_order_acquire) == 0u) {
      return 0u;
    }
    std::lock_guard<std::mutex> guard(lock);
    const uint32_t n = std::min(count, max_items);
    for (uint32_t i = 0u; i < n; ++i) {
      out[i] = items[(head + i) % Capacity];
    }
    head = (head + n) % Capacity;
    count -= n;
    pending.store(count, std::memory_order_release);
    return n;
  }

  void Clear() {
    std::lock_guard<std::mutex> guard(lock);
    head = 0u;
    count = 0u;
    pending.store(0u, std::memory_order_release);
  }
};

/// The un-drained state of each light, by its record, in the order the lights last changed.
struct LightStates {
  std::mutex lock;
  std::list<RefiiLightStateChangeEvent> order;
  std::unordered_map<uint32_t, std::list<RefiiLightStateChangeEvent>::iterator> by_record;
  std::atomic<uint32_t> pending{0u};
  bool stated = false;  // a light since the last level went down

  void Push(RefiiLightStateChangeEvent item) {
    if (item.record_hash == 0u) {
      return;
    }
    std::lock_guard<std::mutex> guard(lock);
    const auto it = by_record.find(item.record_hash);
    if (it != by_record.end()) {
      // A change that states no colour or radius leaves the one stated before it standing.
      const RefiiLightStateChangeEvent& old = *it->second;
      const uint8_t kept = static_cast<uint8_t>(old.flags & ~item.flags);
      if ((kept & REFII_LIGHT_EVENT_HAS_COLOR) != 0u) {
        item.r = old.r;
        item.g = old.g;
        item.b = old.b;
      }
      if ((kept & REFII_LIGHT_EVENT_HAS_RADIUS) != 0u) {
        item.radius = old.radius;
      }
      item.flags = static_cast<uint8_t>(item.flags | kept);
      order.erase(it->second);
      by_record.erase(it);
    }
    order.push_back(item);
    by_record.emplace(item.record_hash, std::prev(order.end()));
    stated = true;
    pending.store(static_cast<uint32_t>(order.size()), std::memory_order_release);
  }

  uint32_t Drain(RefiiLightStateChangeEvent* out, uint32_t max_items) {
    if (out == nullptr || max_items == 0u || pending.load(std::memory_order_acquire) == 0u) {
      return 0u;
    }
    std::lock_guard<std::mutex> guard(lock);
    uint32_t n = 0u;
    while (n < max_items && !order.empty()) {
      by_record.erase(order.front().record_hash);
      out[n++] = order.front();
      order.pop_front();
    }
    pending.store(static_cast<uint32_t>(order.size()), std::memory_order_release);
    return n;
  }

  /// Forgets every state, and tells the host to forget the ones it keeps for lights it has not built.
  void Clear() {
    std::lock_guard<std::mutex> guard(lock);
    const bool tell = stated || (!order.empty() && order.front().record_hash == 0u);
    order.clear();
    by_record.clear();
    stated = false;
    if (tell) {
      RefiiLightStateChangeEvent down{};
      down.flags = REFII_LIGHT_EVENT_LEVEL_DOWN;
      order.push_back(down);
    }
    pending.store(static_cast<uint32_t>(order.size()), std::memory_order_release);
  }
};

LightStates g_light_states;
EventRing<RefiiSnowPushEvent, kMaxSnowEvents> g_snow_ring;

}  // namespace

extern "C" {

void refii_bridge_lighting_push_light_state(const RefiiLightStateChangeEvent* ev) {
  if (ev == nullptr) {
    return;
  }
  g_light_states.Push(*ev);
}

uint32_t refii_bridge_lighting_drain_light_states(RefiiLightStateChangeEvent* out_events,
                                                  uint32_t max_events) {
  return g_light_states.Drain(out_events, max_events);
}

void refii_bridge_lighting_push_snow_pushes(const RefiiSnowPushEvent* ev) {
  if (ev == nullptr) {
    return;
  }
  g_snow_ring.Push(*ev);
}

uint32_t refii_bridge_lighting_drain_snow_pushes(RefiiSnowPushEvent* out_events,
                                                 uint32_t max_events) {
  return g_snow_ring.Drain(out_events, max_events);
}

void refii_bridge_lighting_clear(void) {
  g_light_states.Clear();
  g_snow_ring.Clear();
}

}  // extern "C"
