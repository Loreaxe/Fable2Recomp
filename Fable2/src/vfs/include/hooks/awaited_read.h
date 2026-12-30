#pragma once

#include <chrono>
#include <cstdint>

#include "core/rex_ppc.h"

namespace refii::vfs {

// The request manager a read was last handed to, the `this` of SubmitRequest.
void StateRequestManager(uint32_t manager);

// Stands for as long as the calling thread waits for `request` (LHVFS::CBasicBufferedRequest). A
// read that has not started yet is started past the streaming limits; see awaited_read.cpp.
class AwaitedRead {
 public:
  AwaitedRead(PPCContext& ctx, uint8_t* base, uint32_t request);
  ~AwaitedRead();
  AwaitedRead(const AwaitedRead&) = delete;
  AwaitedRead& operator=(const AwaitedRead&) = delete;

 private:
  uint32_t request_ = 0u;
  int32_t slot_ = -1;
  std::chrono::steady_clock::time_point since_{};
};

}  // namespace refii::vfs
