/**
 ******************************************************************************
 * Xenia : Xbox 360 Emulator Research Project                                 *
 ******************************************************************************
 * Copyright 2013 Ben Vanik. All rights reserved.                             *
 * Released under the BSD license - see LICENSE in the root for more details. *
 ******************************************************************************
 *
 * @modified    Tom Clay, 2026 - Adapted for ReXGlue runtime
 */

#include <rex/filesystem/devices/host_path_device.h>
#include <rex/filesystem/devices/host_path_entry.h>
#include <rex/filesystem/devices/host_path_file.h>

namespace rex::filesystem {

// REFII SHADOW: a write the host refused is remembered on the device, so that a save package it left
// incomplete is put back when it closes (content_manager.cpp) even if the guest never looks.
static void NoteWriteFailed(Entry* entry) {
  static_cast<HostPathDevice*>(entry->device())->NoteWriteFailed(entry->path());
}

HostPathFile::HostPathFile(uint32_t file_access, HostPathEntry* entry,
                           std::unique_ptr<rex::filesystem::FileHandle> file_handle)
    : File(file_access, entry), file_handle_(std::move(file_handle)) {}

HostPathFile::~HostPathFile() = default;

void HostPathFile::Destroy() {
  delete this;
}

X_STATUS HostPathFile::ReadSync(std::span<uint8_t> buffer, size_t byte_offset,
                                size_t* out_bytes_read) {
  if (!(file_access_ & (FileAccess::kGenericRead | FileAccess::kFileReadData))) {
    return X_STATUS_ACCESS_DENIED;
  }

  const bool read_success =
      file_handle_->Read(byte_offset, buffer.data(), buffer.size(), out_bytes_read);
  return read_success ? X_STATUS_SUCCESS : X_STATUS_END_OF_FILE;
}

X_STATUS HostPathFile::WriteSync(std::span<const uint8_t> buffer, size_t byte_offset,
                                 size_t* out_bytes_written) {
  if (!(file_access_ &
        (FileAccess::kGenericWrite | FileAccess::kFileWriteData | FileAccess::kFileAppendData))) {
    return X_STATUS_ACCESS_DENIED;
  }

  // REFII SHADOW: A SHORT WRITE IS NOT A WRITE. POSIX writes what still fits on a full disk and calls
  // that a success; the guest's writers only look at the status (F2 TU1 LHVFS__CWin32File_vf5
  // 0x82B54FB8 counts what it asked for), so the rest is written or the write fails.
  size_t total = 0;
  while (total < buffer.size()) {
    size_t written = 0;
    if (!file_handle_->Write(byte_offset + total, buffer.data() + total, buffer.size() - total,
                             &written) ||
        written == 0) {
      *out_bytes_written = total;
      NoteWriteFailed(entry());
      return X_STATUS_END_OF_FILE;
    }
    total += written;
  }
  *out_bytes_written = total;
  return X_STATUS_SUCCESS;
}

X_STATUS HostPathFile::SetLength(size_t length) {
  if (!(file_access_ & (FileAccess::kGenericWrite | FileAccess::kFileWriteData))) {
    return X_STATUS_ACCESS_DENIED;
  }

  if (file_handle_->SetLength(length)) {
    return X_STATUS_SUCCESS;
  } else {
    NoteWriteFailed(entry());
    return X_STATUS_END_OF_FILE;
  }
}

}  // namespace rex::filesystem
