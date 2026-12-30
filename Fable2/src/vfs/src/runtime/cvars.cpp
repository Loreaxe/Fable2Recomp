#include "loose_asset_hooks.h"
#include <cstdint>

#include "runtime/cvars.h"

#include <algorithm>
#include <atomic>
#include <cctype>
#include <mutex>
#include <string>
#include <string_view>

#include "core/setting_registration.h"

namespace refii::vfs {
namespace {

class VfsSettings final : public rex::SettingOwner {
 public:
  VfsSettings() : rex::SettingOwner("vfs") {}

  REX_SETTING(bool, trace_loose_assets, false, "Log loose asset override lookups and matches.");
  REX_SETTING(bool, trace_vfs, false, "Log Fable 2 VFS/resource manager/bank stream flow.");
  REX_SETTING(bool, trace_vfs_verbose_io, false,
              "Log high-volume Refii VFS stream read/page operations.");
  REX_SETTING(std::string, loose_asset_root, "",
              "Optional host path to loose asset overrides. Defaults to <assets_root>/unpacked.");
};

VfsSettings& Settings() { return refii::settings::Registered<VfsSettings>(); }

// Registered at load, so the registry lists them before anything reads one.
[[maybe_unused]] const VfsSettings& g_registered = Settings();

std::atomic<bool> g_cached_trace_vfs{false};
std::atomic<bool> g_cached_trace_loose_assets{false};
std::atomic<bool> g_cached_trace_verbose_io{false};
std::once_flag g_cvar_cache_once;
std::atomic<bool> g_cvar_cache_ready{false};

void RefreshVfsCvarCache() {
  // REFII'S VFS IS THE ONLY ONE — there is nothing to select, so nothing is cached about it.
  g_cached_trace_vfs.store(Settings().trace_vfs.Get(),
                           std::memory_order_release);
  g_cached_trace_loose_assets.store(Settings().trace_loose_assets.Get(),
                                    std::memory_order_release);
  g_cached_trace_verbose_io.store(Settings().trace_vfs_verbose_io.Get(),
                                  std::memory_order_release);
}

void InitializeVfsCvarCacheSlow() {
  std::call_once(g_cvar_cache_once, [] {
    RefreshVfsCvarCache();
    // Kept for the life of the process: a dropped guard would end the watch.
    static rex::ScopeGuard watches[] = {
        Settings().trace_vfs.OnChange([](const bool&) { RefreshVfsCvarCache(); }),
        Settings().trace_loose_assets.OnChange([](const bool&) { RefreshVfsCvarCache(); }),
        Settings().trace_vfs_verbose_io.OnChange([](const bool&) { RefreshVfsCvarCache(); }),
    };
    (void)watches;
    g_cvar_cache_ready.store(true, std::memory_order_release);
  });
}

inline void EnsureVfsCvarCache() {
  // Double-checked fast path: one relaxed-ish atomic load per call.
  // std::call_once's fast path alone showed up at ~2% of process cycles.
  if (!g_cvar_cache_ready.load(std::memory_order_acquire)) [[unlikely]] {
    InitializeVfsCvarCacheSlow();
  }
}
}  // namespace

extern "C" int32_t refii_bridge_vfs_loose_asset_override_tracing_enabled() {
  EnsureVfsCvarCache();
  return g_cached_trace_loose_assets.load(std::memory_order_acquire);
}

extern "C" int32_t refii_bridge_vfs_tracing_enabled() {
  EnsureVfsCvarCache();
  return g_cached_trace_vfs.load(std::memory_order_acquire);
}

extern "C" int32_t refii_bridge_vfs_verbose_io_tracing_enabled() {
  EnsureVfsCvarCache();
  return g_cached_trace_verbose_io.load(std::memory_order_acquire);
}

extern "C" int32_t refii_bridge_vfs_loose_gameface_binary_overrides_enabled() {
  return true;
}

inline namespace detail {
std::string ConfiguredLooseAssetRoot() {
  return Settings().loose_asset_root.Get();
}
}  // namespace detail
}  // namespace refii::vfs
