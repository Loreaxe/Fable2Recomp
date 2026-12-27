/**
 ******************************************************************************
 * Xenia : Xbox 360 Emulator Research Project                                 *
 ******************************************************************************
 * Copyright 2020 Ben Vanik. All rights reserved.                             *
 * Released under the BSD license - see LICENSE in the root for more details. *
 ******************************************************************************
 *
 * @modified    Tom Clay, 2026 - Adapted for ReXGlue runtime
 */

#pragma once

#include <functional>
#include <mutex>
#include <set>
#include <string>
#include <string_view>
#include <utility>

#include <rex/filesystem/device.h>

namespace rex::filesystem {

class HostPathEntry;

class HostPathDevice : public Device {
 public:
  HostPathDevice(const std::string_view mount_path, const std::filesystem::path& host_path,
                 bool read_only, bool allow_share_delete = false);
  ~HostPathDevice() override;

  bool Initialize() override;
  void Dump(string::StringBuffer* string_buffer) override;
  Entry* ResolvePath(const std::string_view path) override;

  bool is_read_only() const override { return read_only_; }
  // NOTE(tomc): When true, host file handles open with FILE_SHARE_DELETE so an open read
  // handle (e.g. a save-slot preview) does not block an overwrite's
  // delete+recreate. Opt-in per device: content/save devices set it; game-data
  // and read-only devices leave it off (see a5c3a963 ghost-file fix).
  bool allow_share_delete() const { return allow_share_delete_; }
  const std::filesystem::path& host_path() const { return host_path_; }

  // REFII SHADOW: WHAT THE CONTENT MANAGER HAS TO KNOW ABOUT WRITES (content_manager.cpp, "a package
  // is written whole or not at all"). `prepare` runs before the first change to a file below this
  // device; while it answers false the change is refused and nothing on the disk has been touched.
  void set_prepare_write(std::function<bool()> prepare) {
    std::lock_guard<std::mutex> lock(write_mutex_);
    prepare_write_ = std::move(prepare);
  }
  bool PrepareWrite() {
    std::lock_guard<std::mutex> lock(write_mutex_);
    if (prepare_write_) {
      if (!prepare_write_()) {
        return false;
      }
      prepare_write_ = nullptr;
    }
    return true;
  }
  // A file that could not be created, written or resized counts as failed until it is made anew.
  void NoteWriteFailed(std::string_view path) {
    std::lock_guard<std::mutex> lock(write_mutex_);
    failed_writes_.emplace(path);
  }
  void NoteRecreated(std::string_view path) {
    std::lock_guard<std::mutex> lock(write_mutex_);
    failed_writes_.erase(std::string(path));
  }
  bool has_failed_writes() const {
    std::lock_guard<std::mutex> lock(write_mutex_);
    return !failed_writes_.empty();
  }

  const std::string& name() const override { return name_; }
  uint32_t attributes() const override { return 0; }
  uint32_t component_name_max_length() const override { return 255; }

  uint32_t total_allocation_units() const override { return 128 * 1024; }
  uint32_t available_allocation_units() const override { return 128 * 1024; }
  uint32_t sectors_per_allocation_unit() const override { return 1; }
  uint32_t bytes_per_sector() const override { return 0x200; }

 private:
  void PopulateEntry(HostPathEntry* parent_entry);

  std::string name_;
  std::filesystem::path host_path_;
  std::unique_ptr<Entry> root_entry_;
  bool read_only_;
  bool allow_share_delete_;
  mutable std::mutex write_mutex_;
  std::function<bool()> prepare_write_;
  std::set<std::string> failed_writes_;
};

}  // namespace rex::filesystem
