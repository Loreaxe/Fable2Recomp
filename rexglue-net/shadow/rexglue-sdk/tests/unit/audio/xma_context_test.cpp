/**
 * @file        audio/xma_context_test.cpp
 * @brief       XMA decoder context: loop ends, draining and output bookkeeping
 *
 * Based on tests/unit/kernel/xma_decoder_test.cpp of the ReXGlue SDK.
 *
 * @copyright   Copyright (c) 2026 Tom Clay <tomc@tctechstuff.com>
 *              All rights reserved.
 * @license     BSD 3-Clause License
 *              See LICENSE file in the project root for full license text.
 */

#include <catch2/catch_test_macros.hpp>

#include <chrono>
#include <cstdint>
#include <cstring>
#include <future>
#include <memory>
#include <thread>

#include <rex/audio/xma/context.h>
#include <rex/system/xmemory.h>

#include "test_memory.h"

namespace {

using rex::audio::XMA_CONTEXT_DATA;
using rex::audio::XmaContext;
using rex::testing::GetTestMemory;

uint32_t AllocPhysicalZero(uint32_t size) {
  auto& memory = GetTestMemory();
  auto* heap = memory.LookupHeapByType(true, 4096);
  REQUIRE(heap != nullptr);
  uint32_t address = 0;
  REQUIRE(heap->Alloc(size, 4096,
                      rex::memory::kMemoryAllocationReserve | rex::memory::kMemoryAllocationCommit,
                      rex::memory::kMemoryProtectRead | rex::memory::kMemoryProtectWrite, false,
                      &address));
  std::memset(memory.TranslateVirtual(address), 0, size);
  return address;
}

void WriteBits(uint8_t* buffer, uint32_t bit_offset, uint32_t value, uint32_t width) {
  for (uint32_t i = 0; i < width; ++i) {
    const uint32_t pos = bit_offset + i;
    const uint8_t mask = static_cast<uint8_t>(1u << (7u - (pos & 7u)));
    if ((value >> (width - 1 - i)) & 1u)
      buffer[pos >> 3] |= mask;
    else
      buffer[pos >> 3] &= static_cast<uint8_t>(~mask);
  }
}

// Smallest frame the mono decoder accepts, zero except its length field and more frames bit.
constexpr uint32_t kSilentFrameBits = 31;
constexpr uint32_t kHeader = 32;

void WriteSilentFrames(uint8_t* packet, uint32_t count) {
  for (uint32_t i = 0; i < count; ++i) {
    const uint32_t offset = kHeader + i * kSilentFrameBits;
    WriteBits(packet, offset, kSilentFrameBits, 15);
    WriteBits(packet, offset + kSilentFrameBits - 1, i + 1 < count ? 1 : 0, 1);
  }
}

/// One context with one packet in each input buffer and a small output ring.
struct Stream {
  uint32_t context = AllocPhysicalZero(64);
  uint32_t input[2] = {AllocPhysicalZero(2048), AllocPhysicalZero(2048)};
  uint32_t output = AllocPhysicalZero(4096);
  std::shared_ptr<XmaContext> decoder = std::make_shared<XmaContext>();

  Stream() {
    REQUIRE(decoder->Setup(0, &GetTestMemory(), context) == 0);
    decoder->set_is_allocated(true);
  }
  ~Stream() {
    if (hung)
      return;  // the worker still holds the context's lock
    decoder->Release();
    for (uint32_t address : {context, input[0], input[1], output})
      GetTestMemory().LookupHeapByType(true, 4096)->Release(address, nullptr);
  }

  uint8_t* Packet(int index) { return GetTestMemory().TranslateVirtual<uint8_t*>(input[index]); }
  XMA_CONTEXT_DATA Load() { return XMA_CONTEXT_DATA(GetTestMemory().TranslateVirtual(context)); }
  void Store(XMA_CONTEXT_DATA data) { data.Store(GetTestMemory().TranslateVirtual(context)); }

  XMA_CONTEXT_DATA Fresh(uint32_t blocks) {
    XMA_CONTEXT_DATA data = Load();
    data.input_buffer_0_ptr = GetTestMemory().GetPhysicalAddress(input[0]);
    data.input_buffer_0_packet_count = 1;
    data.input_buffer_0_valid = 1;
    data.input_buffer_1_ptr = GetTestMemory().GetPhysicalAddress(input[1]);
    data.input_buffer_1_packet_count = 1;
    data.input_buffer_read_offset = kHeader;
    data.output_buffer_ptr = GetTestMemory().GetPhysicalAddress(output);
    data.output_buffer_block_count = blocks;
    data.output_buffer_valid = 1;
    data.subframe_decode_count = 1;
    data.sample_rate = 3;
    return data;
  }

  /// Runs one Work() on its own thread, so a decoder that never returns fails instead of hanging.
  bool Work() {
    decoder->Enable();
    auto finished = std::make_shared<std::promise<void>>();
    auto done = finished->get_future();
    std::thread([decoder = decoder, finished] {
      decoder->Work();
      finished->set_value();
    }).detach();
    hung = done.wait_for(std::chrono::seconds(10)) != std::future_status::ready;
    return !hung;
  }

  bool hung = false;
};

}  // namespace

TEST_CASE("An XMA loop end inside the packet header is no loop end", "[audio][xma]") {
  Stream stream;
  WriteSilentFrames(stream.Packet(0), 6);
  XMA_CONTEXT_DATA data = stream.Fresh(8);
  data.loop_count = 255;
  data.loop_start = 0;
  data.loop_end = 0;
  stream.Store(data);
  REQUIRE(stream.Work());
  // The stream moves on instead of playing its first frame for ever.
  CHECK(stream.Load().input_buffer_read_offset == kHeader + 3 * kSilentFrameBits);
}

TEST_CASE("An XMA loop end on a frame still loops", "[audio][xma]") {
  Stream stream;
  WriteSilentFrames(stream.Packet(0), 6);
  XMA_CONTEXT_DATA data = stream.Fresh(8);
  data.loop_count = 1;
  data.loop_start = kHeader + kSilentFrameBits;
  data.loop_end = kHeader + kSilentFrameBits;
  data.loop_subframe_end = 3;
  stream.Store(data);
  REQUIRE(stream.Work());
  CHECK(stream.Load().loop_count == 0);
}

TEST_CASE("XMA subframes left over when the input ends are all handed out", "[audio][xma]") {
  Stream stream;
  WriteSilentFrames(stream.Packet(0), 3);
  XMA_CONTEXT_DATA data = stream.Fresh(3);
  data.output_buffer_padding = 1;
  stream.Store(data);
  REQUIRE(stream.Work());

  XMA_CONTEXT_DATA pending = stream.Load();
  REQUIRE(pending.output_buffer_write_offset == 2);
  REQUIRE(pending.output_buffer_valid == 1);
  pending.input_buffer_0_valid = 0;
  pending.output_buffer_read_offset = 2;
  stream.Store(pending);
  REQUIRE(stream.Work());
  CHECK(stream.Load().output_buffer_write_offset == 1);
  CHECK(stream.Load().output_buffer_valid == 1);
}

TEST_CASE("The XMA output buffer stays valid when nothing was written", "[audio][xma]") {
  Stream stream;
  stream.Packet(0)[3] = 0xFF;  // no frame begins in this packet
  stream.Store(stream.Fresh(8));
  REQUIRE(stream.Work());
  CHECK(stream.Load().output_buffer_write_offset == 0);
  CHECK(stream.Load().output_buffer_valid == 1);
}

TEST_CASE("The XMA output buffer is handed back when the ring is full", "[audio][xma]") {
  Stream stream;
  WriteSilentFrames(stream.Packet(0), 3);
  stream.Store(stream.Fresh(4));
  REQUIRE(stream.Work());
  CHECK(stream.Load().output_buffer_write_offset == 0);
  CHECK(stream.Load().output_buffer_valid == 0);
}

TEST_CASE("An XMA read offset at the end of the buffer ends that buffer", "[audio][xma]") {
  Stream stream;
  XMA_CONTEXT_DATA data = stream.Fresh(3);
  data.output_buffer_padding = 1;
  data.input_buffer_read_offset = 2048 * 8;

  SECTION("nothing follows") {
    stream.Store(data);
    REQUIRE(stream.Work());
    CHECK(stream.Load().input_buffer_0_valid == 0);
    CHECK(stream.Load().current_buffer == 1);
    CHECK(stream.Load().input_buffer_read_offset == kHeader);
    CHECK(stream.Load().output_buffer_write_offset == 0);
  }
  SECTION("the second buffer follows") {
    WriteSilentFrames(stream.Packet(1), 3);
    data.input_buffer_1_valid = 1;
    stream.Store(data);
    REQUIRE(stream.Work());
    CHECK(stream.Load().input_buffer_0_valid == 0);
    CHECK(stream.Load().input_buffer_1_valid == 1);
    CHECK(stream.Load().current_buffer == 1);
    CHECK(stream.Load().output_buffer_write_offset == 2);
  }
}
