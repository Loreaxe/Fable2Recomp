// The loader's guest side (src/runtime/include/core/loader_guest.h) against a small stand-in for the game:
// a file, a memory file and OpenInternal in a guest memory of their own. What is checked is that every
// open ends with the bytes the game would have read, and that every object is released once.
// Build: c++ -std=c++23 -DREX_PHYSICAL_OFFSET_IN_CODE=0 -I src/runtime/include \
//            -I rexglue-net/rexglue-sdk/include tools/tests/loader_guest_test.cpp && ./a.out

#include <cstdio>
#include <cstdlib>
#include <vector>

#include "core/loader_guest.h"

namespace {

#define CHECK(what)                                                   \
    do {                                                              \
        if (!(what)) {                                                \
            std::printf("line %d: %s\n", __LINE__, #what);            \
            std::exit(1);                                             \
        }                                                             \
    } while (false)

constexpr uint32_t kOut = 0x100u, kOtherOut = 0x104u, kGameTable = 0x200u, kMemoryTable = 0x300u, kGameFile = 0x400u;
constexpr uint32_t kHeap = 0x1000u, kOld = 0xAAAAAAAAu, kWhole = 1000u, kHash = 0x1234u;
constexpr uint32_t kReleaseCode = 0x82000010u, kSizeCode = 0x82000020u, kMemorySizeCode = 0x82000030u;

alignas(64) uint8_t g_memory[0x10000];
uint32_t g_heap = kHeap;
bool g_no_memory = false;
bool g_open_fails = false;

// What the stand-in for OpenInternal last made its request of.
uint32_t g_read_file, g_read_offset, g_read_size, g_opens, g_files_made, g_files_ended;
std::vector<uint8_t> g_read;

// What the stand-in for the host is to answer, and was told.
bool g_on = true, g_give = true, g_fill = true;
uint32_t g_asked, g_let_go, g_given, g_released, g_whole_stated;
struct Taken {
    uint32_t offset, size;
};

uint32_t Word(uint32_t at) { return refii::loader::detail::Load(g_memory, at); }
void Put(uint32_t at, uint32_t value) {
    const uint32_t swapped = __builtin_bswap32(value);
    std::memcpy(g_memory + at, &swapped, 4);
}
uint8_t Byte(uint32_t at) { return static_cast<uint8_t>(at * 7u + 3u); }  // of the game's file

void ReleaseFile(PPCContext& ctx, uint8_t*) {
    const uint32_t file = ctx.r3.u32;
    CHECK(Word(file) == kMemoryTable && Word(file + 4u) != 0u);  // the game's own file is not ours to release
    Put(file + 4u, Word(file + 4u) - 1u);
    if (Word(file + 4u) == 0u) {
        ++g_files_ended;
        refii::loader::MemoryFileEnds(file);
    }
}

void SizeOf(PPCContext& ctx, uint8_t*) { ctx.r3.u64 = ctx.r3.u32 == kGameFile ? kWhole : Word(ctx.r3.u32 + 32u); }

void CreateMemoryFile(PPCContext& ctx, uint8_t*) {
    ++g_files_made;
    const uint32_t file = g_heap;
    g_heap += 80u;
    Put(file, kMemoryTable);
    Put(file + 4u, 1u);
    Put(file + 12u, g_no_memory ? 0u : g_heap);
    Put(file + 32u, ctx.r4.u32);
    g_heap += (ctx.r4.u32 + 15u) & ~15u;
    Put(ctx.r3.u32, file);
}

// As both games have it: the size asked for when it is -1, `out` cleared first, then a request.
void OpenInternal(PPCContext& ctx, uint8_t* base) {
    ++g_opens;
    CHECK(ctx.r7.u32 == 1u && ctx.r8.u32 == 1u);
    g_read_file = ctx.r3.u32;
    g_read_offset = ctx.r4.u32;
    g_read_size = ctx.r5.u32;
    if (g_read_size == 0xFFFFFFFFu) {
        PPCContext call = ctx;
        SizeOf(call, base);
        g_read_size = call.r3.u32;
    }
    Put(ctx.r6.u32, 0u);
    if (g_open_fails) {
        ctx.r3.u64 = 0;
        return;
    }
    const uint32_t end = g_read_file == kGameFile ? kWhole : Word(g_read_file + 32u);
    CHECK(uint64_t{g_read_offset} + g_read_size <= end);
    g_read.resize(g_read_size);
    for (uint32_t i = 0; i < g_read_size; ++i) {
        g_read[i] = g_read_file == kGameFile ? Byte(g_read_offset + i)
                                             : g_memory[Word(g_read_file + 12u) + g_read_offset + i];
    }
    if (g_read_file != kGameFile) {
        Put(g_read_file + 4u, Word(g_read_file + 4u) + 1u);  // the request holds its file
    }
    Put(ctx.r6.u32, 0xBEEFu);
    ctx.r3.u64 = 1;
}

constexpr refii::loader::Game kGame{&OpenInternal, &CreateMemoryFile, 6u, 5000u};

// The game's open by hash: finds the file, then OpenInternal through the hook, then answers.
uint32_t Open(uint32_t hash, uint32_t offset, uint32_t size, bool by_hash = true) {
    PPCContext ctx{};
    ctx.r3.u64 = kGameFile;
    ctx.r4.u64 = offset;
    ctx.r5.u64 = size;
    ctx.r6.u64 = kOut;
    ctx.r7.u64 = 1;
    ctx.r8.u64 = 1;
    const refii::loader::OpenByHash stated(hash, by_hash ? kOut : kOtherOut);
    Put(kOut, kOld);
    refii::loader::OpenFile(ctx, g_memory, kGame);
    return ctx.r3.u32;
}

bool ReadIs(uint32_t offset, uint32_t size) {
    if (g_read.size() != size) {
        return false;
    }
    for (uint32_t i = 0; i < size; ++i) {
        if (g_read[i] != Byte(offset + i)) {
            return false;
        }
    }
    return true;
}

}  // namespace

const PPCFuncMapping kPPCFuncMappings[] = {
    {kReleaseCode, &ReleaseFile}, {kSizeCode, &SizeOf}, {kMemorySizeCode, &SizeOf}, {0, nullptr}};

extern "C" {
int32_t refii_loader_on(void) { return g_on ? 1 : 0; }
void* refii_loader_take(uint32_t hash, uint32_t offset, uint32_t size, uint32_t whole, uint32_t held_limit) {
    ++g_asked;
    CHECK(hash == kHash && held_limit == 5000u);
    g_whole_stated = whole;
    return g_give && uint64_t{offset} + size <= whole ? new Taken{offset, size} : nullptr;
}
int32_t refii_loader_fill(void* taken, uint8_t* out) {
    const Taken range = *static_cast<Taken*>(taken);
    delete static_cast<Taken*>(taken);
    ++g_let_go;
    if (out == nullptr || !g_fill) {
        return 0;
    }
    for (uint32_t i = 0; i < range.size; ++i) {
        out[i] = Byte(range.offset + i);
    }
    return 1;
}
void refii_loader_given(uint32_t, uint32_t) { ++g_given; }
void refii_loader_released(uint32_t) { ++g_released; }
}

int main(int argc, char**) {
    g_on = argc == 1;  // any argument: the loader off
    Put(kGameFile, kGameTable);
    Put(kGameTable + 6u * 4u, kSizeCode);
    Put(kMemoryTable + 2u * 4u, kReleaseCode);
    Put(kMemoryTable + 6u * 4u, kMemorySizeCode);

    if (!g_on) {
        CHECK(Open(kHash, 10, 20) == 1u && g_read_file == kGameFile && ReadIs(10, 20) && g_asked == 0);
        std::puts("loader_guest_test: ok, off");
        return 0;
    }

    // A range from the middle, and the whole by "to the end": the game's bytes, out of a memory file that
    // only the request still holds.
    CHECK(Open(kHash, 300, 200) == 1u && Word(kOut) == 0xBEEFu);
    CHECK(g_read_file != kGameFile && g_read_offset == 0u && ReadIs(300, 200) && g_whole_stated == kWhole);
    CHECK(Word(g_read_file + 4u) == 1u && g_files_ended == 0u && g_given == 1u);
    CHECK(Open(kHash, 0, 0xFFFFFFFFu) == 1u && g_read_file != kGameFile && ReadIs(0, kWhole));
    PPCContext last{};
    last.r3.u64 = g_read_file;
    ReleaseFile(last, g_memory);
    CHECK(g_files_ended == 1u && g_released == 1u);

    // The host has nothing, or the end is asked for from inside the file: the game reads its own.
    g_give = false;
    CHECK(Open(kHash, 300, 200) == 1u && g_read_file == kGameFile && ReadIs(300, 200) && g_files_made == 2u);
    g_give = true;

    // Another open than the one by hash (another `out`), and no hash: the host is not asked.
    const uint32_t asked = g_asked;
    CHECK(Open(kHash, 0, 10, false) == 1u && g_read_file == kGameFile && ReadIs(0, 10));
    CHECK(Open(0u, 0, 10) == 1u && g_read_file == kGameFile && g_asked == asked);

    // No memory for the file, or no bytes after all: the file goes again and the game reads its own.
    for (bool* const fault : {&g_no_memory, &g_fill}) {
        *fault = !*fault;
        const uint32_t ended = g_files_ended;
        CHECK(Open(kHash, 5, 10) == 1u && g_read_file == kGameFile && ReadIs(5, 10));
        CHECK(g_files_ended == ended + 1u);
        *fault = !*fault;
    }

    // The game cannot make the request: its answer stands and the file goes.
    g_open_fails = true;
    const uint32_t opens = g_opens, ended = g_files_ended;
    CHECK(Open(kHash, 5, 10) == 0u && Word(kOut) == 0u && g_opens == opens + 1u && g_files_ended == ended + 1u);

    CHECK(g_let_go == g_files_made);
    std::puts("loader_guest_test: ok");
    return 0;
}
