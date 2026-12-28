using System.Collections.Generic;
using Refii.Animations;
using GdUnit4;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// A clip the guest holds: the same pair stated tick after tick. The drawn clip has to come to rest,
/// not run on and be snapped back.
/// </summary>
[TestSuite]
public class HeldClipTests
{
    private const double Tick = 1.0 / 15.0;
    private const double Frame = 1.0 / 30.0;

    /// <summary>Plays <paramref name="playing"/> ticks from <paramref name="from"/>, then holds; two frames a tick.</summary>
    private static List<double> Play(Engine_ClipPlayhead playhead, double from, int playing, int held, bool readWhileHeld = true)
    {
        var drawn = new List<double>();
        for (int n = 1; n <= playing + held; ++n)
        {
            int at = System.Math.Min(n, playing);
            if (n <= playing || readWhileHeld)
            {
                playhead.Observe(from + ((at - 1) * Tick), from + (at * Tick), (uint)(100 + n), 7.3, loop: true, cut: false,
                    drawTick: 99.0 + n);
            }

            drawn.Add(playhead.Advance(Frame, 99.0 + n));
            drawn.Add(playhead.Advance(Frame, 99.5 + n));
        }

        return drawn;
    }

    [TestCase]
    public void AHeldClipComesToRest()
    {
        var playhead = new Engine_ClipPlayhead();
        List<double> drawn = Play(playhead, 4.0, playing: 6, held: 120);

        for (int i = 1; i < drawn.Count; ++i)
        {
            AssertThat(drawn[i] - drawn[i - 1]).OverrideFailureMessage($"frame {i} went back {drawn[i - 1] - drawn[i]:F3} s").IsGreater(-0.01);
        }

        AssertThat(playhead.Held).IsTrue();
        AssertThat(drawn[^1]).IsEqualApprox(drawn[^40], 0.001);
        // At rest no further than the reference's own lead past what the guest stated.
        AssertThat(drawn[^1]).IsBetween(4.0 + (6 * Tick) - 0.01, 4.0 + (8 * Tick));
    }

    [TestCase]
    public void AClipHeldAfterItsFirstStepComesToRest()
    {
        // The hero's turn at Murgo's stall: one step from 0, then the same pair for 220 ticks.
        var playhead = new Engine_ClipPlayhead();
        List<double> drawn = Play(playhead, 0.0, playing: 1, held: 220);
        for (int i = 1; i < drawn.Count; ++i)
        {
            AssertThat(drawn[i] - drawn[i - 1]).OverrideFailureMessage($"frame {i} went back").IsGreater(-0.01);
        }
    }

    [TestCase]
    public void AHeldClipGoesOnWithoutAJump()
    {
        var playhead = new Engine_ClipPlayhead();
        List<double> drawn = Play(playhead, 4.0, playing: 6, held: 60);
        double last = drawn[^1];
        for (int n = 1; n <= 30; ++n)
        {
            double at = 4.0 + ((6 + n) * Tick);
            playhead.Observe(at - Tick, at, (uint)(166 + n), 7.3, loop: true, cut: false, drawTick: 165.0 + n);
            foreach (double sub in new[] { 0.0, 0.5 })
            {
                double now = playhead.Advance(Frame, 165.0 + n + sub);
                AssertThat(now - last).IsBetween(-0.01, 2.0 * Frame);
                last = now;
            }
        }

        AssertThat(playhead.Held).IsFalse();
        AssertThat(last).IsBetween(4.0 + (34 * Tick), 4.0 + (37 * Tick));
    }

    [TestCase]
    public void APairOneTickLateIsNotHeld()
    {
        var playhead = new Engine_ClipPlayhead();
        playhead.Observe(1.0, 1.0 + Tick, 100u, 7.3, loop: true, cut: false, drawTick: 99.5);
        playhead.Observe(1.0, 1.0 + Tick, 101u, 7.3, loop: true, cut: false, drawTick: 100.5);
        AssertThat(playhead.Held).IsFalse();
    }

    [TestCase]
    public void AClipThatIsNotReadIsNotHeld()
    {
        var playhead = new Engine_ClipPlayhead();
        Play(playhead, 1.0, playing: 4, held: 6, readWhileHeld: false);
        AssertThat(playhead.Held).IsFalse();
    }
}
