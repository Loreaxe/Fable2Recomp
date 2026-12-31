#include "core/old_settings.h"

#include <charconv>
#include <cstdint>
#include <fstream>
#include <iterator>
#include <utility>

#include "core/rex_log.h"

namespace refii::settings {
namespace {

/// Old name, new name. An empty new name: 0.16 has nothing in its place.
constexpr std::pair<const char*, const char*> kOldNames[] = {
    {"anisotropic_override", "gpu.anisotropic_override"},
    {"async_shader_compilation", "gpu.xenos.async_shader_compilation"},
    {"clear_memory_page_state", "gpu.xenos.clear_memory_page_state"},
    {"d3d12_adapter", "gpu.d3d12.adapter"},
    {"d3d12_allow_variable_refresh_rate_and_tearing", "gpu.d3d12.allow_tearing"},
    {"d3d12_bindless", "gpu.d3d12.bindless"},
    {"d3d12_break_on_error", "gpu.d3d12.break_on_error"},
    {"d3d12_break_on_warning", "gpu.d3d12.break_on_warning"},
    {"d3d12_debug", "gpu.d3d12.debug"},
    {"d3d12_dxbc_disasm", "gpu.d3d12.dxbc_disasm"},
    {"d3d12_dxbc_disasm_dxilconv", "gpu.d3d12.dxbc_disasm_dxilconv"},
    {"d3d12_pipeline_creation_threads", "gpu.d3d12.pipeline_creation_threads"},
    {"d3d12_queue_priority", "gpu.d3d12.queue_priority"},
    {"d3d12_readback_memexport", "gpu.d3d12.readback_memexport"},
    {"d3d12_readback_resolve", "gpu.d3d12.readback_resolve"},
    {"d3d12_submit_on_primary_buffer_end", "gpu.d3d12.submit_on_primary_buffer_end"},
    {"d3d12_tessellation_wireframe", "gpu.d3d12.tessellation_wireframe"},
    {"d3d12_tiled_shared_memory", "gpu.d3d12.tiled_shared_memory"},
    {"depth_float24_convert_in_pixel_shader", "gpu.xenos.depth_float24_convert_in_pixel_shader"},
    {"depth_float24_round", "gpu.xenos.depth_float24_round"},
    {"depth_transfer_not_equal_test", "gpu.xenos.depth_transfer_not_equal_test"},
    {"direct_host_resolve", "gpu.xenos.direct_host_resolve"},
    {"draw_resolution_scale_x", "gpu.resolution_scale_x"},
    {"draw_resolution_scale_y", "gpu.resolution_scale_y"},
    {"draw_resolution_scaled_texture_offsets", "gpu.xenos.draw_resolution_scaled_texture_offsets"},
    {"dump_shaders", "gpu.xenos.dump_shaders"},
    {"dxbc_source_map", "gpu.d3d12.dxbc_source_map"},
    {"dxbc_switch", "gpu.d3d12.dxbc_switch"},
    {"execute_unclipped_draw_vs_on_cpu", "gpu.xenos.execute_unclipped_draw_vs_on_cpu"},
    {"execute_unclipped_draw_vs_on_cpu_for_psi_render_backend",
     "gpu.xenos.execute_unclipped_draw_vs_on_cpu_for_psi_render_backend"},
    {"execute_unclipped_draw_vs_on_cpu_with_scissor",
     "gpu.xenos.execute_unclipped_draw_vs_on_cpu_with_scissor"},
    {"force_convert_line_loops_to_strips", "gpu.xenos.force_convert_line_loops_to_strips"},
    {"force_convert_quad_lists_to_triangle_lists",
     "gpu.xenos.force_convert_quad_lists_to_triangle_lists"},
    {"force_convert_triangle_fans_to_lists", "gpu.xenos.force_convert_triangle_fans_to_lists"},
    {"gamma_render_target_as_unorm16", "gpu.xenos.gamma_render_target_as_unorm16"},
    {"gpu_3d_to_2d_texture", "gpu.xenos.texture_3d_to_2d"},
    {"gpu_debug_markers", "gpu.d3d12.debug_markers"},
    {"half_pixel_offset", "gpu.xenos.half_pixel_offset"},
    {"mrt_edram_used_range_clamp_to_min", "gpu.xenos.mrt_edram_used_range_clamp_to_min"},
    {"native_2x_msaa", "gpu.xenos.native_2x_msaa"},
    {"native_stencil_value_output", "gpu.d3d12.native_stencil_value_output"},
    {"native_stencil_value_output_d3d12_intel", "gpu.d3d12.native_stencil_value_output_intel"},
    {"occlusion_query_enable", "gpu.xenos.occlusion_query_enable"},
    {"pre_mask_resolve_l2_block", "gpu.xenos.pre_mask_resolve_l2_block"},
    {"present_allow_overscan_cutoff", "gpu.xenos.present_allow_overscan_cutoff"},
    {"present_dither", "gpu.xenos.present_dither"},
    {"present_letterbox", "gpu.xenos.present_letterbox"},
    {"present_render_pass_clear", "gpu.vulkan.render_pass_clear"},
    {"present_safe_area_x", "gpu.xenos.present_safe_area_x"},
    {"present_safe_area_y", "gpu.xenos.present_safe_area_y"},
    {"primitive_processor_cache_min_indices", "gpu.xenos.primitive_processor_cache_min_indices"},
    {"query_occlusion_fake_sample_count", "gpu.xenos.query_occlusion_fake_sample_count"},
    {"readback_memexport", "gpu.xenos.readback_memexport"},
    {"readback_memexport_fast", "gpu.xenos.readback_memexport_fast"},
    {"readback_resolve", "gpu.xenos.readback_resolve"},
    {"readback_resolve_half_pixel_offset", "gpu.xenos.readback_resolve_half_pixel_offset"},
    {"render_target_path_d3d12", "gpu.d3d12.render_target_path"},
    {"render_target_path_vulkan", "gpu.vulkan.render_target_path"},
    {"resolve_resolution_scale_fill_half_pixel_offset",
     "gpu.xenos.resolve_resolution_scale_fill_half_pixel_offset"},
    {"snorm16_render_target_full_range", "gpu.xenos.snorm16_render_target_full_range"},
    {"store_shaders", "gpu.xenos.store_shaders"},
    {"swap_post_effect", "gpu.xenos.swap_post_effect"},
    {"texture_cache_memory_limit_hard", "gpu.xenos.texture_cache_memory_limit_hard"},
    {"texture_cache_memory_limit_render_to_texture",
     "gpu.xenos.texture_cache_memory_limit_render_to_texture"},
    {"texture_cache_memory_limit_soft", "gpu.xenos.texture_cache_memory_limit_soft"},
    {"texture_cache_memory_limit_soft_lifetime",
     "gpu.xenos.texture_cache_memory_limit_soft_lifetime"},
    {"use_fuzzy_alpha_epsilon", "gpu.d3d12.use_fuzzy_alpha_epsilon"},
    {"vsync", "gpu.vsync"},
    {"vulkan_allow_present_mode_fifo_relaxed", "gpu.vulkan.allow_present_mode_fifo_relaxed"},
    {"vulkan_allow_present_mode_immediate", "gpu.vulkan.allow_present_mode_immediate"},
    {"vulkan_allow_present_mode_mailbox", "gpu.vulkan.allow_present_mode_mailbox"},
    {"vulkan_async_skip_incomplete_frames", "gpu.vulkan.async_skip_incomplete_frames"},
    {"vulkan_device", "gpu.vulkan.device"},
    {"vulkan_dynamic_rendering", "gpu.vulkan.dynamic_rendering"},
    {"vulkan_force_convert_quad_lists_to_triangle_lists",
     "gpu.vulkan.force_convert_quad_lists_to_triangle_lists"},
    {"vulkan_force_expand_point_sprites_in_vs", "gpu.vulkan.force_expand_point_sprites_in_vs"},
    {"vulkan_force_expand_rectangle_lists_in_vs", "gpu.vulkan.force_expand_rectangle_lists_in_vs"},
    {"vulkan_log_debug_messages", "gpu.vulkan.log_debug_messages"},
    {"vulkan_pipeline_creation_threads", "gpu.vulkan.pipeline_creation_threads"},
    {"vulkan_prefer_fill_mode_non_solid", "gpu.vulkan.prefer_fill_mode_non_solid"},
    {"vulkan_prefer_geometry_shader", "gpu.vulkan.prefer_geometry_shader"},
    {"vulkan_prefer_vertex_pipeline_stores_and_atomics",
     "gpu.vulkan.prefer_vertex_pipeline_stores_and_atomics"},
    {"vulkan_readback_memexport", "gpu.vulkan.readback_memexport"},
    {"vulkan_readback_resolve", "gpu.vulkan.readback_resolve"},
    {"vulkan_require_fill_mode_non_solid", "gpu.vulkan.require_fill_mode_non_solid"},
    {"vulkan_require_geometry_shader", "gpu.vulkan.require_geometry_shader"},
    {"vulkan_sparse_shared_memory", "gpu.vulkan.sparse_shared_memory"},
    {"vulkan_submit_on_primary_buffer_end", "gpu.vulkan.submit_on_primary_buffer_end"},
    {"vulkan_tessellation_wireframe", "gpu.vulkan.tessellation_wireframe"},
    {"vulkan_validation_enabled", "gpu.vulkan.validation"},
    {"rexnet", "rexnet.enabled"},
    {"rexnet_bootstrap", "rexnet.bootstrap"},
    {"rexnet_connect", "rexnet.connect"},
    {"rexnet_display_name", "rexnet.display_name"},
    {"rexnet_force_tunnel", "rexnet.force_tunnel"},
    {"rexnet_game_port", "rexnet.game_port"},
    {"rexnet_idle_wait_ms", "rexnet.idle_wait_ms"},
    {"rexnet_listen_port", "rexnet.listen_port"},
    {"rexnet_syslink", "rexnet.syslink"},
    {"gpu_allow_invalid_fetch_constants", ""},
    {"present_effect", ""},
    {"present_cas_additional_sharpness", ""},
    {"present_fsr_max_upsampling_passes", ""},
    {"present_fsr_sharpness_reduction", ""},
    {"host_present_from_non_ui_thread", ""},
    {"non_seamless_cube_map", ""},
    {"vulkan_require_fragment_stores_and_atomics", ""},
    {"vulkan_require_vertex_pipeline_stores_and_atomics", ""},
    {"writable_executable_memory", ""},
    {"xam_trace_msgs", ""},
    // The SDK drops these from a config file. The host states the first three on the command line,
    // which wins over the file.
    {"headless", "kernel.headless"},
    {"user_language", "kernel.user_language"},
    {"user_country", "kernel.user_country"},
    {"license_mask", "kernel.license_mask"},
    {"hid_mappings_file", "hid.sdl.mappings_file"},
    {"video_driver", "ui.sdl.video_driver"},
    // Set below, or stated by the host.
    {"resolution_scale", ""},
    {"log_file", ""},
    {"log_max_files", ""},
    {"log_max_file_size_mb", ""},
    {"log_dir", ""},
    {"log_prefix", ""},
    {"gpu_plugin", ""},
    {"cache_path", ""},
};

/// 0.10 kept 20 files of 5 MB each unless the file said otherwise.
constexpr int64_t kOldLogFiles = 20;
constexpr int64_t kOldLogFileMegabytes = 5;

std::string_view Trimmed(std::string_view text) {
  const size_t first = text.find_first_not_of(" \t\r");
  if (first == std::string_view::npos) {
    return {};
  }
  return text.substr(first, text.find_last_not_of(" \t\r") - first + 1);
}

/// The value after the equals sign. False when it is not one of the forms the launcher writes.
bool ReadValue(std::string_view text, std::string& value) {
  value.clear();
  if (text.empty()) {
    return false;
  }
  if (text.front() == '\'') {
    const size_t end = text.find('\'', 1);
    if (end == std::string_view::npos) {
      return false;
    }
    value = text.substr(1, end - 1);
    return true;
  }
  if (text.front() != '"') {
    value = Trimmed(text.substr(0, text.find('#')));
    return !value.empty() && value.front() != '[' && value.front() != '{';
  }
  for (size_t i = 1; i < text.size(); ++i) {
    if (text[i] == '"') {
      return true;
    }
    if (text[i] != '\\') {
      value += text[i];
      continue;
    }
    if (++i == text.size()) {
      return false;
    }
    switch (text[i]) {
      case '\\':
      case '"':
        value += text[i];
        break;
      case 't':
        value += '\t';
        break;
      case 'n':
        value += '\n';
        break;
      case 'r':
        value += '\r';
        break;
      default:
        return false;
    }
  }
  return false;
}

int64_t WholeNumber(const std::map<std::string, std::string, std::less<>>& values,
                    std::string_view name, int64_t fallback) {
  const auto found = values.find(name);
  if (found == values.end()) {
    return fallback;
  }
  int64_t number = 0;
  const char* const end = found->second.data() + found->second.size();
  const auto read = std::from_chars(found->second.data(), end, number);
  return read.ec == std::errc() && read.ptr == end ? number : fallback;
}

}  // namespace

std::map<std::string, std::string, std::less<>> ReadFlatSettings(std::string_view text) {
  std::map<std::string, std::string, std::less<>> values;
  if (text.starts_with("\xEF\xBB\xBF")) {
    text.remove_prefix(3);
  }
  while (!text.empty()) {
    const size_t newline = text.find('\n');
    const std::string_view line = Trimmed(text.substr(0, newline));
    text.remove_prefix(newline == std::string_view::npos ? text.size() : newline + 1);
    if (line.starts_with('[')) {
      break;
    }
    const size_t equals = line.find('=');
    if (line.empty() || line.front() == '#' || equals == std::string_view::npos) {
      continue;
    }
    std::string value;
    if (ReadValue(Trimmed(line.substr(equals + 1)), value)) {
      values.insert_or_assign(std::string(Trimmed(line.substr(0, equals))), std::move(value));
    }
  }
  return values;
}

std::map<std::string, std::string, std::less<>> ReadFlatSettings(const std::filesystem::path& file) {
  std::ifstream in(file, std::ios::binary);
  if (!in.is_open()) {
    return {};
  }
  const std::string text((std::istreambuf_iterator<char>(in)), std::istreambuf_iterator<char>());
  return ReadFlatSettings(std::string_view(text));
}

rex::Result<void> CarryOverOldSettings(rex::SettingsRegistry& settings,
                                       const std::filesystem::path& file) {
  using rex::SettingLayer;
  for (const auto& [old_name, new_name] : kOldNames) {
    settings.AddAlias(old_name, new_name);
  }

  const auto values = ReadFlatSettings(file);
  // A value the setting refuses must not keep the game from starting, as with the SDK's own reading
  // of the file.
  const auto state = [&settings](std::string_view name, std::string_view value) {
    if (auto set = settings.SetText(SettingLayer::kFile, name, value); !set) {
      REXLOG_WARN("Refii: {} from an old config name is ignored, {}", name,
                  set.error().GetDescription());
    }
  };

  if (const int64_t scale = WholeNumber(values, "resolution_scale", 1); scale != 1) {
    // The launcher wrote the single ones too, at 1.
    settings.AddAlias("draw_resolution_scale_x", "");
    settings.AddAlias("draw_resolution_scale_y", "");
    state("gpu.resolution_scale_x", std::to_string(scale));
    state("gpu.resolution_scale_y", std::to_string(scale));
  }
  if (const auto log = values.find("log_file"); log != values.end() && !log->second.empty()) {
    state("log.file", log->second);
  }
  if (const auto plugin = values.find("gpu_plugin");
      plugin != values.end() && !plugin->second.empty()) {
    state("gpu.driver", "any");
  }

  int64_t files = WholeNumber(values, "log_max_files", kOldLogFiles);
  int64_t megabytes = WholeNumber(values, "log_max_file_size_mb", kOldLogFileMegabytes);
  if (files < 1 || files > 100) {
    files = kOldLogFiles;
  }
  if (megabytes < 1 || megabytes > 100) {
    megabytes = kOldLogFileMegabytes;
  }
  // 0.10 wrote every line of the log out at once, and its interval was off (0 in every file the
  // launcher writes). 0.16 waits for a warning or for its interval, so with the 0 carried over the
  // last lines before a crash never reached the file.
  if (auto set = settings.SetText(SettingLayer::kTitle, "log.flush_level", "info"); !set) {
    return set;
  }
  // The title layer: a player who writes log.folder_budget or log.flush_level itself wins.
  return settings.SetText(SettingLayer::kTitle, "log.folder_budget",
                          std::to_string(files * megabytes * 1024 * 1024));
}

}  // namespace refii::settings
