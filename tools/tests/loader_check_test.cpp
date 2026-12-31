// The loader check (src/runtime/include/core/loader_check_core.h): what the guest read against what
// Godot's mount holds for the same range, on a thread of its own, without a guest and without Godot.
// Build: c++ -std=c++20 -pthread -I src/runtime/include tools/tests/loader_check_test.cpp \
//            src/runtime/src/core/loader_check_core.cpp && ./a.out

#include <atomic>
#include <cstdio>
#include <cstdlib>
#include <map>
#include <string>
#include <thread>
#include <vector>

#include "core/loader_check_core.h"

using refii::vfs::LoaderCheck;
using refii::vfs::LoaderCheckNumbers;
using refii::vfs::LoaderCheckSource;

namespace {

#define CHECK(what)                                                   \
    do {                                                              \
        if (!(what)) {                                                \
            std::printf("line %d: %s\n", __LINE__, #what);            \
            std::exit(1);                                             \
        }                                                             \
    } while (false)

constexpr uint32_t kFile = 0x11u, kEmpty = 0x22u, kMod = 0x33u, kRefused = 0x44u, kUnknown = 0x55u;

struct Mount {
    std::map<std::string, std::vector<uint8_t>> files;
    std::atomic<int> reads{0};
    std::atomic<int> asked{0};
    std::atomic<bool> hold{false};
    std::atomic<bool> held{false};
    std::vector<std::string> lines;  // written by the check's thread, read after Stop

    Mount() {
        std::vector<uint8_t> bytes(100000);
        for (size_t i = 0; i < bytes.size(); ++i) {
            bytes[i] = static_cast<uint8_t>(i * 7u + (i >> 8));
        }
        files = {{"file", bytes}, {"empty", {}}, {"mod", bytes}, {"refused", bytes}};
    }

    LoaderCheckSource Source() {
        return LoaderCheckSource{
            .name =
                [this](uint32_t hash) -> std::string {
                    ++asked;
                    switch (hash) {
                        case kFile: return "file";
                        case kEmpty: return "empty";
                        case kMod: return "mod";
                        case kRefused: return "refused";
                        default: return {};
                    }
                },
            .is_override = [](const std::string& path) { return path == "mod"; },
            .size =
                [this](const std::string& path, uint32_t& size) {
                    size = static_cast<uint32_t>(files.at(path).size());
                    return true;
                },
            .read =
                [this](const std::string& path, uint8_t* out, uint32_t count, uint32_t& written) {
                    ++reads;
                    while (hold) {
                        held = true;
                        std::this_thread::yield();
                    }
                    const auto& bytes = files.at(path);
                    written = static_cast<uint32_t>(std::min<size_t>(count, bytes.size()));
                    std::copy_n(bytes.begin(), written, out);
                    return path != "refused";
                }};
    }

    LoaderCheck::Log Log() {
        return [this](bool, const std::string& line) { lines.push_back(line); };
    }
};

void Read(LoaderCheck& check, uint32_t request, uint32_t hash, uint32_t offset, uint32_t size,
          const std::vector<uint8_t>& bytes) {
    check.Created(request);
    check.Opened(request, hash, offset, size, 0x82000000u, true);
    if (check.WantsBytes(request)) {
        check.Bytes(request, bytes.data(), static_cast<uint32_t>(bytes.size()));
    }
}

std::vector<uint8_t> Part(const Mount& mount, size_t offset, size_t size) {
    const auto& bytes = mount.files.at("file");
    return {bytes.begin() + static_cast<long>(offset), bytes.begin() + static_cast<long>(offset + size)};
}

}  // namespace

int main() {
    // Ranges: the front, the middle, up to the last byte, to the end, and a buffer longer than asked.
    {
        Mount mount;
        LoaderCheck check(true, mount.Source(), mount.Log(), {});
        check.Resume();
        Read(check, 1, kFile, 0, 84, Part(mount, 0, 84));
        Read(check, 2, kFile, 84, 5000, Part(mount, 84, 5000));
        Read(check, 3, kFile, 99999, 1, Part(mount, 99999, 1));
        Read(check, 4, kFile, 40000, LoaderCheck::kToTheEnd, Part(mount, 40000, 60000));
        Read(check, 5, kFile, 100, 50, Part(mount, 100, 2048));
        check.Drain();
        const LoaderCheckNumbers n = check.Numbers();
        CHECK(n.same == 5 && n.different == 0 && n.too_short == 0);
        CHECK(n.same_bytes == 84 + 5000 + 1 + 60000 + 50);
        CHECK(n.opened == 5 && n.opened_bytes == 84 + 5000 + 1 + 50);
        CHECK(mount.reads == 1);  // one file, read once
    }

    // One wrong byte, the wrong offset, a file longer than the guest's.
    {
        Mount mount;
        LoaderCheck check(true, mount.Source(), mount.Log(), {});
        check.Resume();
        auto wrong = Part(mount, 200, 300);
        wrong[17] ^= 0xFFu;
        Read(check, 1, kFile, 200, 300, wrong);
        Read(check, 2, kFile, 201, 300, Part(mount, 200, 300));
        Read(check, 3, kFile, 0, LoaderCheck::kToTheEnd, Part(mount, 0, 99000));
        check.Drain();
        CHECK(check.Numbers().different == 3 && check.Numbers().same == 0);
        check.Stop();
        CHECK(mount.lines.at(0).find("1 bytes unlike, the first at +0x11") != std::string::npos);
        CHECK(mount.lines.at(2).find("100000 bytes") != std::string::npos);
    }

    // Past the end, also where offset + size leaves 32 bits; the empty file; what is not compared.
    {
        Mount mount;
        LoaderCheck check(true, mount.Source(), mount.Log(), {});
        check.Resume();
        Read(check, 1, kFile, 99990, 20, std::vector<uint8_t>(20));
        Read(check, 2, kFile, 0xFFFFFFF0u, 32, std::vector<uint8_t>(32));
        Read(check, 3, kEmpty, 0, LoaderCheck::kToTheEnd, {});
        check.Bytes(3, "", 0);  // the empty vector has no address
        Read(check, 4, kMod, 0, 10, std::vector<uint8_t>(10));
        Read(check, 5, kRefused, 0, 10, std::vector<uint8_t>(10));
        Read(check, 6, kUnknown, 0, 10, std::vector<uint8_t>(10));
        check.Drain();
        const LoaderCheckNumbers n = check.Numbers();
        CHECK(n.too_short == 2 && n.different == 0 && n.same == 1);
        CHECK(n.overridden == 1 && n.unreadable == 1 && n.not_mounted == 1);
    }

    // The bytes are taken once. A request released before anyone took them, and another at its address:
    // the old hash is not held against the new bytes. Released twice does nothing.
    {
        Mount mount;
        LoaderCheck check(true, mount.Source(), mount.Log(), {});
        check.Resume();
        Read(check, 1, kFile, 0, 100, Part(mount, 0, 100));
        CHECK(!check.WantsBytes(1));
        check.Bytes(1, "wrong", 5);
        check.Opened(2, kFile, 0, 100, 0, true);
        check.Created(2);
        check.Created(2);
        CHECK(!check.WantsBytes(2));
        check.Bytes(2, "wrong", 5);
        CHECK(!check.WantsBytes(3));
        check.Drain();
        const LoaderCheckNumbers n = check.Numbers();
        CHECK(n.same == 1 && n.different == 0 && n.unread == 1);
    }

    // The guest's buffer may change as soon as Bytes is back; past the limit copies are dropped.
    {
        Mount mount;
        LoaderCheck check(true, mount.Source(), mount.Log(), {.waiting_bytes = 1000});
        check.Resume();
        mount.hold = true;
        auto bytes = Part(mount, 0, 600);
        Read(check, 1, kFile, 0, 600, bytes);
        std::fill(bytes.begin(), bytes.end(), uint8_t{0});
        Read(check, 2, kFile, 0, 600, bytes);
        CHECK(check.Numbers().dropped == 1);
        mount.hold = false;
        check.Drain();
        CHECK(check.Numbers().same == 1 && check.Numbers().different == 0);
        Read(check, 3, kFile, 0, 600, Part(mount, 0, 600));
        check.Drain();
        CHECK(check.Numbers().same == 2);  // the room is given back
    }

    // Godot goes: Stop waits for the read that runs, drops the rest, and nothing asks afterwards.
    {
        Mount mount;
        LoaderCheck check(true, mount.Source(), mount.Log(), {});
        check.Resume();
        mount.hold = true;
        Read(check, 1, kFile, 0, 100, Part(mount, 0, 100));
        while (!mount.held) {
            std::this_thread::yield();
        }
        Read(check, 2, kFile, 0, 100, Part(mount, 0, 100));
        std::atomic<bool> stopped{false};
        std::thread stop([&] {
            check.Stop();
            stopped = true;
        });
        std::this_thread::sleep_for(std::chrono::milliseconds(50));
        CHECK(!stopped);
        mount.hold = false;
        stop.join();
        const int asked = mount.asked;
        CHECK(check.Numbers().same == 1 && check.Numbers().dropped == 1);
        Read(check, 3, kFile, 0, 100, Part(mount, 0, 100));
        CHECK(mount.asked == asked && !check.WantsBytes(3));
        check.Stop();
        check.Resume();
        Read(check, 4, kFile, 0, 100, Part(mount, 0, 100));
        check.Drain();
        CHECK(check.Numbers().same == 2);
    }

    // A read that does not end does not hold Stop; the check works on afterwards.
    {
        Mount mount;
        LoaderCheck::Limits limits;
        limits.stop_wait = std::chrono::milliseconds(30);
        LoaderCheck check(true, mount.Source(), mount.Log(), limits);
        check.Resume();
        mount.hold = true;
        Read(check, 1, kFile, 0, 100, Part(mount, 0, 100));
        while (!mount.held) {
            std::this_thread::yield();
        }
        const auto since = std::chrono::steady_clock::now();
        check.Stop();
        CHECK(std::chrono::steady_clock::now() - since < std::chrono::seconds(5));
        mount.hold = false;
        check.Resume();
        Read(check, 2, kFile, 0, 100, Part(mount, 0, 100));
        check.Drain();
        CHECK(check.Numbers().same == 2);
    }

    // Before Godot answers nothing is asked; "count" never takes bytes; waits by kind.
    {
        Mount mount;
        LoaderCheck early(true, mount.Source(), mount.Log(), {});
        Read(early, 1, kFile, 0, 100, Part(mount, 0, 100));
        CHECK(early.Numbers().opened == 1 && mount.asked == 0);

        LoaderCheck count(false, mount.Source(), mount.Log(), {});
        count.Resume();
        Read(count, 1, kFile, 0, 100, Part(mount, 0, 100));
        CHECK(!count.WantsBytes(1));
        count.Submitted(true);
        count.Submitted(false);
        count.Waited(1, 150'000'000u);
        count.Waited(9, 2'000'000u);
        const LoaderCheckNumbers n = count.Numbers();
        CHECK(n.submitted_by_hash == 1 && n.submitted_other == 1);
        CHECK(n.waits == 1 && n.waits_other == 1 && n.waits_long == 1 && n.wait_longest_ns == 150'000'000u);
        CHECK(mount.asked == 0);
    }

    // Several threads on one hash.
    {
        Mount mount;
        LoaderCheck check(true, mount.Source(), mount.Log(), {});
        check.Resume();
        std::vector<std::thread> threads;
        for (uint32_t t = 0; t < 4; ++t) {
            threads.emplace_back([&, t] {
                for (uint32_t i = 0; i < 500; ++i) {
                    const uint32_t offset = (i * 97u + t * 13u) % 90000u;
                    Read(check, 1000u * (t + 1u) + i % 8u, kFile, offset, 2000, Part(mount, offset, 2000));
                }
            });
        }
        for (auto& thread : threads) {
            thread.join();
        }
        check.Drain();
        const LoaderCheckNumbers n = check.Numbers();
        CHECK(n.same + n.dropped == 2000 && n.different == 0 && n.too_short == 0);
        CHECK(n.cost_calls >= 6000);

        // The price of a copy on the calling thread, for the reader of this test.
        std::printf("cost: %.2f us a call, longest %.0f us\n",
                    static_cast<double>(n.cost_ns) / static_cast<double>(n.cost_calls) / 1000.0,
                    static_cast<double>(n.cost_longest_ns) / 1000.0);
    }

    std::puts("loader_check_test: ok");
    return 0;
}
