// The loader's rules (src/runtime/include/core/loader_core.h): which opens Godot's bytes answer, which stay
// the game's, and what is kept, without a guest and without Godot.
// Build: c++ -std=c++20 -pthread -I src/runtime/include tools/tests/loader_test.cpp \
//            src/runtime/src/core/loader_core.cpp && ./a.out

#include <algorithm>
#include <atomic>
#include <cstdio>
#include <cstdlib>
#include <map>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#include "core/loader_core.h"

using refii::vfs::Loader;
using refii::vfs::LoaderKinds;
using refii::vfs::LoaderNumbers;
using refii::vfs::LoaderSource;

namespace {

#define CHECK(what)                                                   \
    do {                                                              \
        if (!(what)) {                                                \
            std::printf("line %d: %s\n", __LINE__, #what);            \
            std::exit(1);                                             \
        }                                                             \
    } while (false)

constexpr uint32_t kModel = 1u, kTexture = 2u, kDatabase = 3u, kLarge = 4u, kRefused = 5u, kUnknown = 9u;
constexpr uint32_t kSmall = 10000u, kBig = 300000u;
constexpr uint64_t kNoLimit = ~uint64_t{0};
constexpr LoaderKinds kAll{.models = true, .textures = true};
constexpr Loader::Limits kLimits{.kept_bytes = 1000000u, .file_bytes = 500000u, .at_once_bytes = 20000u};

struct Mount {
    std::map<std::string, std::vector<uint8_t>> files;
    std::atomic<int> reads{0};
    std::atomic<int> asked{0};
    std::atomic<uint64_t> bytes_read{0};
    std::atomic<bool> hold{false};
    std::atomic<bool> held{false};
    std::atomic<bool> modded{false};
    std::atomic<bool> download{false};
    std::mutex lines_mutex;
    std::vector<std::string> lines;

    static std::vector<uint8_t> Fill(uint32_t size, uint32_t seed) {
        std::vector<uint8_t> bytes(size);
        for (uint32_t i = 0; i < size; ++i) {
            bytes[i] = static_cast<uint8_t>(i * 7u + (i >> 8) + seed);
        }
        return bytes;
    }

    Mount() {
        files = {{"art/a.mdl", Fill(kSmall, 1)},
                 {"art/B.TEX", Fill(kSmall, 2)},
                 {"data/c.gdb", Fill(kSmall, 3)},
                 {"art/large.mdl", Fill(kBig, 4)},
                 {"art/refused.mdl", Fill(kSmall, 5)}};
    }

    LoaderSource Source() {
        return LoaderSource{
            .name =
                [this](uint32_t hash) -> std::string {
                    ++asked;
                    switch (hash) {
                        case kModel: return "art/a.mdl";
                        case kTexture: return "art/B.TEX";
                        case kDatabase: return "data/c.gdb";
                        case kLarge: return "art/large.mdl";
                        case kRefused: return "art/refused.mdl";
                        default: return {};
                    }
                },
            .is_override = [this](const std::string&) { return modded.load(); },
            .is_download = [this](const std::string&) { return download.load(); },
            .read =
                [this](const std::string& path, uint32_t offset, uint8_t* out, uint32_t count, uint32_t& whole) {
                    ++reads;
                    bytes_read += count;
                    while (hold) {
                        held = true;
                        std::this_thread::yield();
                    }
                    const std::vector<uint8_t>& file = files.at(path);
                    whole = static_cast<uint32_t>(file.size());
                    if (uint64_t{offset} + count <= whole) {
                        std::copy_n(file.begin() + offset, count, out);
                    }
                    return path != "art/refused.mdl";
                }};
    }

    Loader::Log Log() {
        return [this](bool, const std::string& line) {
            const std::scoped_lock lock(lines_mutex);
            lines.push_back(line);
        };
    }

    // The whole file is there, and the range asked for starts at its own place in it.
    bool Same(const Loader::Range& range, const std::string& path, uint32_t offset) {
        return range.bytes != nullptr && range.at == offset && *range.bytes == files.at(path);
    }
    bool Holds(const Loader::Range& range, const std::string& path, uint32_t offset, uint32_t size) {
        return range.bytes != nullptr && uint64_t{range.at} + size <= range.bytes->size() &&
               std::equal(range.bytes->begin() + range.at, range.bytes->begin() + range.at + size,
                          files.at(path).begin() + offset);
    }
};

}  // namespace

int main() {
    CHECK(LoaderKinds{.models = true}.Holds("art/a.mdl.gmd") && !LoaderKinds{.textures = true}.Holds("a.gmd"));
    CHECK(!kAll.Holds("a.gdb") && !kAll.Holds("hero.save") && !kAll.Holds("mdl") && !kAll.Holds(""));

    // A small file is read at once and kept; its ranges need no second read.
    {
        Mount mount;
        Loader loader(kAll, mount.Source(), mount.Log(), kLimits);
        CHECK(loader.Take(kModel, 0, 84, kSmall, kNoLimit).bytes == nullptr && mount.asked == 0);  // before Godot
        loader.Resume();
        CHECK(mount.Same(loader.Take(kModel, 0, 84, kSmall, kNoLimit), "art/a.mdl", 0));
        CHECK(mount.Same(loader.Take(kModel, 84, kSmall - 84, kSmall, kNoLimit), "art/a.mdl", 84));
        CHECK(mount.Same(loader.Take(kTexture, kSmall - 1, 1, kSmall, kNoLimit), "art/B.TEX", kSmall - 1));
        const LoaderNumbers n = loader.Numbers();
        CHECK(mount.reads == 2 && n.given == 3 && n.given_kept == 1 && n.kept == 2 * kSmall);
        CHECK(n.given_bytes == kSmall + 1);
    }

    // Left to the game: another kind, no such file, an empty range, past the end (32 bits left too), a
    // file larger than any that is taken.
    {
        Mount mount;
        Loader loader({.models = true}, mount.Source(), mount.Log(), kLimits);
        loader.Resume();
        CHECK(loader.Take(kTexture, 0, 10, kSmall, kNoLimit).bytes == nullptr);
        CHECK(loader.Take(kDatabase, 0, 10, kSmall, kNoLimit).bytes == nullptr);
        CHECK(loader.Take(kUnknown, 0, 10, kSmall, kNoLimit).bytes == nullptr);
        CHECK(loader.Take(kModel, 0, 0, kSmall, kNoLimit).bytes == nullptr);
        CHECK(loader.Take(kModel, kSmall - 5, 10, kSmall, kNoLimit).bytes == nullptr);
        CHECK(loader.Take(kModel, 0xFFFFFFF0u, 32, kSmall, kNoLimit).bytes == nullptr);
        CHECK(loader.Take(kModel, 0, 10, 600000, kNoLimit).bytes == nullptr);
        const LoaderNumbers n = loader.Numbers();
        CHECK(n.other_kind == 2 && n.not_mounted == 1 && n.bad_range == 4 && mount.reads == 0);
    }

    // A mod's file is not answered from what was kept of the game's; nor is a download's. Gone again, it is.
    {
        Mount mount;
        Loader loader(kAll, mount.Source(), mount.Log(), kLimits);
        loader.Resume();
        CHECK(loader.Take(kModel, 0, 10, kSmall, kNoLimit).bytes != nullptr);
        mount.modded = true;
        CHECK(loader.Take(kModel, 0, 10, kSmall, kNoLimit).bytes == nullptr);
        mount.modded = false;
        mount.download = true;
        CHECK(loader.Take(kModel, 0, 10, kSmall, kNoLimit).bytes == nullptr);
        mount.download = false;
        CHECK(loader.Take(kModel, 0, 10, kSmall, kNoLimit).bytes != nullptr);
        CHECK(loader.Numbers().overridden == 1 && loader.Numbers().download == 1);
    }

    // Another length than the game's, and a refused read: the game's, told once, not read again.
    {
        Mount mount;
        Loader loader(kAll, mount.Source(), mount.Log(), kLimits);
        loader.Resume();
        CHECK(loader.Take(kModel, 0, 10, kSmall + 1, kNoLimit).bytes == nullptr);
        CHECK(loader.Take(kModel, 0, 10, kSmall + 1, kNoLimit).bytes == nullptr);
        CHECK(loader.Take(kRefused, 0, 10, kSmall, kNoLimit).bytes == nullptr);
        CHECK(mount.reads == 2 && loader.Numbers().unlike == 3 && mount.lines.size() == 2);
        // Kept with one length, asked for with another.
        CHECK(loader.Take(kTexture, 0, 10, kSmall, kNoLimit).bytes != nullptr);
        CHECK(loader.Take(kTexture, 0, 10, kSmall - 1, kNoLimit).bytes == nullptr);
    }

    // A large file: a small range of it is read alone, and the file fetched when more of it is to come. A
    // large range is the game's while the file is not there. Nobody waits for the fetch.
    {
        Mount mount;
        Loader loader(kAll, mount.Source(), mount.Log(), kLimits);
        loader.Resume();
        CHECK(loader.Take(kLarge, 1000, kBig - 1000, kBig, kNoLimit).bytes == nullptr);
        loader.Drain();
        CHECK(mount.reads == 0);
        CHECK(mount.Holds(loader.Take(kLarge, kBig - 92, 92, kBig, kNoLimit), "art/large.mdl", kBig - 92, 92));
        loader.Drain();
        CHECK(mount.reads == 1 && mount.bytes_read == 92 && loader.Numbers().kept == 0);
        mount.hold = true;
        CHECK(loader.Take(kLarge, 0, 50000, kBig, kNoLimit).bytes == nullptr);
        CHECK(loader.Take(kLarge, 100, 50000, kBig, kNoLimit).bytes == nullptr);
        mount.hold = false;
        loader.Drain();
        CHECK(mount.reads == 2 && mount.bytes_read == 92 + kBig);
        CHECK(mount.Same(loader.Take(kLarge, 100, 100, kBig, kNoLimit), "art/large.mdl", 100));
        const LoaderNumbers n = loader.Numbers();
        CHECK(n.late == 3 && n.given_kept == 1 && n.ranges_read == 1 && n.files_read == 1);
    }
    {
        Mount mount;
        Loader loader(kAll, mount.Source(), mount.Log(), kLimits);
        loader.Resume();
        CHECK(mount.Holds(loader.Take(kLarge, 0, 92, kBig, kNoLimit), "art/large.mdl", 0, 92));
        loader.Drain();
        CHECK(mount.reads == 2 && mount.bytes_read == 92 + kBig);
        CHECK(mount.Same(loader.Take(kLarge, 92, kBig - 92, kBig, kNoLimit), "art/large.mdl", 92));
        // Another length than the game's shows from a range too.
        CHECK(loader.Take(kModel, 0, 10, kBig, kNoLimit).bytes == nullptr && loader.Numbers().unlike == 1);
    }

    // What the game holds, and its limit: back below it once files end. An address used again, an unknown
    // file, and one that ends twice do not throw the count off.
    {
        Mount mount;
        Loader loader(kAll, mount.Source(), mount.Log(), kLimits);
        loader.Resume();
        CHECK(loader.Take(kModel, 0, 600, kSmall, 1000).bytes != nullptr);
        loader.Given(0x1000, 600);
        CHECK(loader.Take(kModel, 0, 600, kSmall, 1000).bytes == nullptr && loader.Numbers().full == 1);
        loader.Released(0x2000);
        loader.Released(0x1000);
        loader.Released(0x1000);
        CHECK(loader.Numbers().held == 0);
        loader.Given(0x1000, 600);
        loader.Given(0x1000, 100);
        CHECK(loader.Numbers().held == 100 && loader.Numbers().held_most == 600);
        CHECK(loader.Take(kModel, 0, 600, kSmall, 1000).bytes != nullptr);
    }

    // The least recently used goes, and a range in use outlives its file.
    {
        Mount mount;
        Loader::Limits limits = kLimits;
        limits.kept_bytes = 2 * kSmall;
        mount.files["art/c.mdl"] = Mount::Fill(kSmall, 6);
        LoaderSource source = mount.Source();
        source.name = [](uint32_t hash) -> std::string {
            return hash == 1 ? "art/a.mdl" : hash == 2 ? "art/B.TEX" : "art/c.mdl";
        };
        Loader loader(kAll, source, mount.Log(), limits);
        loader.Resume();
        const Loader::Range first = loader.Take(1, 0, 10, kSmall, kNoLimit);
        const Loader::Range second = loader.Take(2, 0, 10, kSmall, kNoLimit);
        CHECK(loader.Take(1, 0, 10, kSmall, kNoLimit).bytes != nullptr);
        CHECK(loader.Take(3, 0, 10, kSmall, kNoLimit).bytes != nullptr);
        CHECK(mount.reads == 3 && loader.Numbers().kept == 2 * kSmall);
        CHECK(loader.Take(1, 0, 10, kSmall, kNoLimit).bytes != nullptr && mount.reads == 3);
        CHECK(loader.Take(2, 0, 10, kSmall, kNoLimit).bytes != nullptr && mount.reads == 4);
        CHECK(mount.Same(first, "art/a.mdl", 0) && mount.Same(second, "art/B.TEX", 0));
    }

    // Godot goes while a read runs: Stop waits for it, and nothing asks afterwards. A new mount keeps
    // nothing of the old one.
    {
        Mount mount;
        Loader loader(kAll, mount.Source(), mount.Log(), kLimits);
        loader.Resume();
        CHECK(loader.Take(kModel, 0, 10, kSmall, kNoLimit).bytes != nullptr);
        for (const uint32_t hash : {kLarge, kTexture}) {  // on the loader's thread, on the game's
            mount.hold = true;
            mount.held = false;
            const uint32_t size = hash == kLarge ? 50000u : 10u;
            std::thread game([&] { loader.Take(hash, 0, size, hash == kLarge ? kBig : kSmall, kNoLimit); });
            while (!mount.held) {
                std::this_thread::yield();
            }
            std::atomic<bool> stopped{false};
            std::thread stop([&] {
                loader.Stop();
                stopped = true;
            });
            std::this_thread::sleep_for(std::chrono::milliseconds(50));
            CHECK(!stopped);
            mount.hold = false;
            stop.join();
            game.join();
            const int asked = mount.asked;
            CHECK(loader.Take(kModel, 0, 10, kSmall, kNoLimit).bytes == nullptr && mount.asked == asked);
            CHECK(loader.Numbers().kept == 0);
            loader.Resume();
        }
        mount.files["art/a.mdl"] = Mount::Fill(kSmall, 77);
        CHECK(mount.Same(loader.Take(kModel, 0, 10, kSmall, kNoLimit), "art/a.mdl", 0));
    }

    // A read that does not end, on the game's thread or the loader's own, does not hold Stop. What it
    // brings after the next mount is not kept, and the loader works on.
    for (const uint32_t hash : {kModel, kLarge}) {
        Mount mount;
        Loader::Limits limits = kLimits;
        limits.stop_wait = std::chrono::milliseconds(30);
        Loader loader(kAll, mount.Source(), mount.Log(), limits);
        loader.Resume();
        mount.hold = true;
        const uint32_t whole = hash == kLarge ? kBig : kSmall, size = hash == kLarge ? 50000u : 10u;
        std::thread game([&] { loader.Take(hash, 0, size, whole, kNoLimit); });
        while (!mount.held) {
            std::this_thread::yield();
        }
        const auto since = std::chrono::steady_clock::now();
        loader.Stop();
        CHECK(std::chrono::steady_clock::now() - since < std::chrono::seconds(5));
        CHECK(mount.lines.size() == 2);  // that a read is left alone, and the numbers
        loader.Resume();
        const int reads = mount.reads;
        mount.hold = false;
        game.join();
        loader.Drain();
        CHECK(loader.Numbers().kept == 0 && mount.reads == reads);
        CHECK(loader.Take(kLarge, 0, 50000, kBig, kNoLimit).bytes == nullptr);
        loader.Drain();
        CHECK(mount.Same(loader.Take(kLarge, 0, 50000, kBig, kNoLimit), "art/large.mdl", 0));
        CHECK(mount.reads == reads + 1);
    }

    // Many threads, few files, room for little, and Godot coming and going: right bytes or none.
    {
        Mount mount;
        Loader::Limits limits = kLimits;
        limits.kept_bytes = kBig + kSmall;
        Loader loader(kAll, mount.Source(), mount.Log(), limits);
        loader.Resume();
        std::atomic<uint32_t> answered{0};
        std::atomic<bool> wrong{false};
        std::vector<std::thread> threads;
        for (uint32_t t = 0; t < 4; ++t) {
            threads.emplace_back([&, t] {
                for (uint32_t i = 0; i < 3000; ++i) {
                    const uint32_t pick = (i + t) % 3u;
                    const uint32_t hash = pick == 0 ? kModel : pick == 1 ? kTexture : kLarge;
                    const char* const path = pick == 0 ? "art/a.mdl" : pick == 1 ? "art/B.TEX" : "art/large.mdl";
                    const uint32_t whole = pick == 2 ? kBig : kSmall;
                    const Loader::Range range = loader.Take(hash, i % 5000u, 1000, whole, kNoLimit);
                    if (range.bytes != nullptr) {
                        ++answered;
                        const uint32_t file = 0x1000u * (t + 1u) + i % 8u;
                        loader.Given(file, 1000);
                        wrong = wrong || !mount.Holds(range, path, i % 5000u, 1000);
                        loader.Released(file);
                    }
                }
            });
        }
        for (int i = 0; i < 20; ++i) {
            std::this_thread::sleep_for(std::chrono::milliseconds(2));
            loader.Resume();
        }
        for (auto& thread : threads) {
            thread.join();
        }
        CHECK(!wrong && answered > 0 && loader.Numbers().held == 0);
        CHECK(loader.Numbers().kept_most <= limits.kept_bytes);
    }

    std::puts("loader_test: ok");
    return 0;
}
