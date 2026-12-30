// refii — the payload side of the ReXGlue runtime bridge.
//
// DEFINES THE rex:: SYMBOLS THE PAYLOAD CALLS, INSIDE THE PAYLOAD. The generated code and
// the hooks call rex:: functions by their C++ names, and those names cannot be changed —
// ReXGlue's codegen emits them and is not ours to alter. Each one is defined here as a
// forwarder to the C entry in core/rex_payload_bridge.h.
//
// The mangled name is then RESOLVED WITHIN THE MODULE rather than imported, so nothing
// crosses to the host but C. That is what lets a payload built by the player's compiler —
// on Windows, one whose C++ ABI is not ours — link against libraries we built.
//
// This file compiles ONLY into the payload (REFII_PAYLOAD_CORE_SOURCES). Building it into
// refii_runtime as well would give the host two definitions of every one of these.
//
// COMPILED -fvisibility=hidden, and it does not work without that. These definitions collide
// with librexbase's and librexppc's own, and the payload is dlopen'd RTLD_GLOBAL — the global
// scope is searched ahead of refii_runtime's link group, so an EXPORTED copy captures
// refii_runtime's lazily bound call and rex_bridge_host.cpp's forwarder recurses into itself
// until the stack ends. Set in src/payload/CMakeLists.txt and in GameCodeBuild.CompileAllAsync,
// one per build path. ReXGlue 0.16 marks its classes REX_API, which would export the member
// over that option; the visibility attribute on each definition below is what decides.

#include "core/rex_payload_bridge.h"

#include <rex/chrono.h>

#if defined(REFII_PAYLOAD_LOCAL_PPC)
#include <csetjmp>
#include <cstdlib>

#include <rex/platform/dynlib.h>
#include <rex/ppc/context.h>
#include <rex/ppc/mmio.h>
#include <rex/ppc/recompiled_code.h>
#endif

#if defined(_WIN32)
#define REFII_PAYLOAD_LOCAL
#else
#define REFII_PAYLOAD_LOCAL __attribute__((visibility("hidden")))
#endif

namespace rex {

// The guest's time base (mftb). refii's own clock modes — off, paced, driven — live behind the
// C entry; the SDK's clock is only what the entry falls back to.
REFII_PAYLOAD_LOCAL uint64_t Clock::QueryGuestTickCount() {
  return refii_bridge_rex_query_guest_tick_count();
}

}  // namespace rex

// THE PPC HELPERS, only where the payload's C++ ABI is not the SDK's: the launcher's Windows build
// defines REFII_PAYLOAD_LOCAL_PPC, and REX_BUILDING_PPC with it, so the SDK's headers declare these
// as the module's own instead of imports. Everywhere else the module takes them from librexppc.
#if defined(REFII_PAYLOAD_LOCAL_PPC)

namespace rex::platform {

std::span<const u8> FindImageSection(const void* image, std::string_view name) {
  // The one caller names its section by a literal, so the view ends in NUL.
  size_t size = 0;
  const uint8_t* data = refii_bridge_rex_find_image_section(image, name.data(), &size);
  return {data, size};
}

}  // namespace rex::platform

namespace rex::ppc {

namespace {

u32 HostRead(void*, u32 address) {
  return refii_bridge_rex_mmio_load32(address);
}

void HostWrite(void*, u32 address, u32 value) {
  refii_bridge_rex_mmio_store32(address, value);
}

}  // namespace

namespace detail {

// The host's own slots hold the devices; the module's copy only leads there.
MMIORecipient mmio_slots[2]{{nullptr, HostRead, HostWrite}, {nullptr, HostRead, HostWrite}};

}  // namespace detail

PPCFunc* ResolveFunction(u32 guest_address) {
  return reinterpret_cast<PPCFunc*>(refii_bridge_rex_resolve_indirect_function(guest_address));
}

void Trap(PPCContext& ctx, u8* base, u16 trap_type) {
  refii_bridge_rex_ppc_trap(&ctx, base, trap_type);
}

std::jmp_buf& GetJumpBuffer(u32 address) {
  return *static_cast<std::jmp_buf*>(refii_bridge_rex_ppc_jump_buffer(address));
}

// Jumped from here, by the C library whose setjmp filled the buffer.
void LongJump(u32 address, int value) {
  std::longjmp(GetJumpBuffer(address), value);
}

void UnimplementedInstruction(const char* opcode) {
  refii_bridge_rex_ppc_unimplemented(opcode);
  std::abort();
}

u32 MMIOLoad32(u32 address) {
  return refii_bridge_rex_mmio_load32(address);
}

void MMIOStore32(u32 address, u32 value) {
  refii_bridge_rex_mmio_store32(address, value);
}

u8 MMIOLoad8(u32 address) {
  return static_cast<u8>(MMIOLoad32(address & ~3u) >> ((3 - (address & 3)) * 8));
}

u16 MMIOLoad16(u32 address) {
  return static_cast<u16>(MMIOLoad32(address & ~3u) >> ((2 - (address & 2)) * 8));
}

void MMIONarrowStore(u32 address, u32 size) {
  refii_bridge_rex_mmio_narrow_store(address, size);
  std::abort();
}

}  // namespace rex::ppc

#endif  // REFII_PAYLOAD_LOCAL_PPC
