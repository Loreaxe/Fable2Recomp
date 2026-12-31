// What waits between the guest's sound and the output (src/runtime/include/core/audio_reserve.h), played
// through with devices of several sizes, stalls and a change of device, without a guest and without Godot.
// Build: c++ -std=c++20 -Wall -Wextra -Werror -I src/runtime/include tools/tests/audio_reserve_test.cpp && ./a.out

#include <cstdint>
#include <cstdio>
#include <cstdlib>

#include "core/audio_reserve.h"

using refii::vfs::AudioBurstMeter;
using refii::vfs::AudioCredits;

namespace {

#define CHECK(what)                                        \
    do {                                                   \
        if (!(what)) {                                     \
            std::printf("line %d: %s\n", __LINE__, #what); \
            std::exit(1);                                  \
        }                                                  \
    } while (false)

constexpr uint32_t kFrame = 256;
constexpr uint32_t kMixStep = 512;

struct Sound {
    AudioBurstMeter meter;
    AudioCredits credits;
    uint64_t now = 1'000'000;
    uint32_t rate = 48000;
    uint32_t held = 8;      // credits the kernel's semaphore holds, 8 at most
    uint32_t waiting = 0;   // frames
    uint32_t reserve = 0;
    uint32_t most_reserve = 0;
    uint32_t lost = 0;
    uint32_t missing = 0;
    uint32_t ahead = 0;     // samples mixed and not yet asked for by the device
    double left = 0.0;      // guest samples taken off the ring and not used

    void Credit(uint32_t frames) {
        held += frames;
        if (held > 8) {
            lost += held - 8;
            held = 8;
        }
    }
    void Guest() {
        while (held != 0) {
            --held;
            ++waiting;
            Credit(credits.Submitted(1));
        }
    }
    // The driver's callback for `period` samples of the device's: as many steps as that needs.
    void Period(uint32_t period) {
        while (ahead < period) {
            const double samples = kMixStep * 48000.0 / rate;
            bool short_of_frames = false;
            while (left < samples) {
                if (waiting != 0) {
                    --waiting;
                    Credit(credits.Consumed(1));
                } else {
                    short_of_frames = true;
                    ++missing;
                }
                left += kFrame;
            }
            left -= samples;
            const uint32_t wanted = meter.Step(now, static_cast<uint32_t>(samples), short_of_frames);
            if (wanted > reserve) {
                Credit(credits.AddReserve(wanted - reserve));
            } else {
                credits.DropReserve(reserve - wanted);
            }
            reserve = wanted;
            most_reserve = reserve > most_reserve ? reserve : most_reserve;
            now += 50;
            ahead += kMixStep;
        }
        ahead -= period;
    }
    void Play(uint32_t period, double seconds) {
        const uint64_t end = now + static_cast<uint64_t>(seconds * 1e6);
        uint64_t next = now;
        while (next < end) {
            now = next > now ? next : now;
            Guest();
            Period(period);
            next += period * 1'000'000ull / rate;
        }
        now = next > now ? next : now;
    }
    // Nothing runs for `ms`; the device then takes all it missed back to back, the guest a step behind.
    void Stall(uint32_t period, uint32_t ms) {
        now += ms * 1000ull;
        for (uint32_t i = 0; i < ms * rate / 1000 / period; ++i) {
            Period(period);
        }
        Guest();
    }
};

}  // namespace

int main() {
    // The finding of 31 Dec 2026: two stalls of 100 ms within two seconds on a 1024-sample device.
    for (const uint32_t period : {256u, 480u, 512u, 1024u, 1440u}) {
        Sound sound;
        sound.Play(period, 5.0);
        CHECK(sound.missing == 0);
        for (int i = 0; i < 2; ++i) {
            sound.Stall(period, 100);
            sound.Play(period, 0.9);
        }
        CHECK(sound.missing > 0);
        sound.Play(period, 3.0);
        sound.Guest();
        std::printf("%4u samples, two stalls: at most %u frames, %u at the end\n", period, sound.most_reserve,
                    sound.reserve);
        CHECK(sound.most_reserve == 0 && sound.waiting == 8 && sound.lost == 0);
    }

    // One stall after another for two seconds: the reserve may help then, but it does not stay.
    {
        Sound sound;
        sound.Play(1024, 2.0);
        for (int i = 0; i < 20; ++i) {
            sound.Stall(1024, 100);
        }
        sound.Play(1024, 10.0);
        sound.Guest();
        std::printf("1024 samples, twenty stalls: at most %u frames, %u at the end\n", sound.most_reserve,
                    sound.reserve);
        CHECK(sound.reserve == 0 && sound.waiting == 8 && sound.lost == 0);
    }

    // A device that really asks for more: covered within a second and for good, stalls or not.
    for (const uint32_t period : {2304u, 3072u, 4096u, 8192u}) {
        Sound sound;
        sound.Play(period, 3.0);
        CHECK(sound.missing > 0);
        sound.missing = 0;
        sound.Play(period, 30.0);
        const uint32_t reserve = sound.reserve;
        CHECK(sound.missing == 0);
        sound.Stall(period, 400);
        sound.Play(period, 1.0);
        sound.Stall(period, 400);
        sound.missing = 0;
        sound.Play(period, 30.0);
        std::printf("%4u samples: %u frames, after two stalls %u\n", period, reserve, sound.reserve);
        // 2304 is four steps and five in turn: the reserve is right for either.
        CHECK(sound.reserve == reserve || (period == 2304 && sound.reserve == reserve + 2));
        CHECK(sound.missing == 0 && sound.lost == 0 && reserve * kFrame < period);
    }

    // The player goes from such a device to an ordinary one and back: the delay goes too, unheard.
    {
        Sound sound;
        sound.Play(4096, 3.0);
        CHECK(sound.reserve == 10);
        sound.missing = 0;
        sound.Play(1024, 10.0);
        sound.Guest();
        CHECK(sound.reserve == 0 && sound.waiting == 8 && sound.missing == 0 && sound.lost == 0);
        sound.Play(4096, 3.0);
        CHECK(sound.reserve == 10 && sound.lost == 0);
    }

    // A fast device's steps are not taken for one endless burst.
    {
        Sound sound;
        sound.rate = 192000;
        for (int i = 0; i < 5; ++i) {
            sound.Play(512, 0.5);
            sound.Stall(512, 100);
        }
        CHECK(sound.most_reserve == 0);
    }

    // Now and then the output's thread is stopped within a large burst: no reason to let go.
    {
        AudioBurstMeter meter;
        uint64_t now = 1'000'000;
        uint32_t reserve = 0;
        for (uint32_t period = 0; period < 400; ++period) {
            for (uint32_t step = 0; step < 8; ++step) {
                now += period % 3 == 0 && step == 4 ? 6000 : 50;
                reserve = meter.Step(now, kMixStep, period < 20);
            }
            CHECK(period < 40 || reserve == 10);
            now += 78'000;
        }
    }

    std::puts("audio_reserve_test: ok");
    return 0;
}
