namespace Refii.Tests.Material;

using System;
using GdUnit4;
using Godot;
using Refii.Core;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>Fable 3's screen shadow mask: which lights draw into it, its block and size, and the cascades it reads.</summary>
[TestSuite]
public class ClassicScreenShadowFable3Tests
{
    private const int Casts = 1, Mask = 2, Off = 4;

    private static Engine_ClassicLights.Light Light(int type, int flags, float colour = 1f) => new(
        Vector3.Zero, 1f, new Vector3(colour, 0f, 0f), 1f, Vector3.Up, type, 10f, 0.5f, 1f, flags, 0u, 3);

    [TestCase]
    public void TheMaskTakesEveryMappedSpotAndNothingElse()
    {
        const int spot = Engine_ClassicLights.Light.Spot;
        AssertThat(Engine_ClassicSpotShadows.DrawsIntoMask(Light(spot, Casts), true)).IsTrue();
        AssertThat(Engine_ClassicSpotShadows.DrawsIntoMask(Light(spot, Casts), false)).IsFalse();
        AssertThat(Engine_ClassicSpotShadows.DrawsIntoMask(Light(spot, Casts | Off), true)).IsFalse();
        AssertThat(Engine_ClassicSpotShadows.DrawsIntoMask(Light(Engine_ClassicLights.Light.Point, Casts), true)).IsFalse();
    }

    [TestCase]
    public void TheSunNeedsItsFlagsAndAColour()
    {
        const int sun = Engine_ClassicLights.Light.Directional;
        AssertThat(Engine_ClassicSpotShadows.SunCaster(Light(sun, Casts | Mask))).IsTrue();
        AssertThat(Engine_ClassicSpotShadows.SunCaster(Light(sun, Casts))).IsFalse();
        AssertThat(Engine_ClassicSpotShadows.SunCaster(Light(sun, Mask))).IsFalse();
        AssertThat(Engine_ClassicSpotShadows.SunCaster(Light(sun, Casts | Mask | Off))).IsFalse();
        AssertThat(Engine_ClassicSpotShadows.SunCaster(Light(sun, Casts | Mask, 0f))).IsFalse();
    }

    [TestCase]
    public void TheBlockHoldsTheHalfSizeTheCountsAndTheSpots()
    {
        var rows = new float[16];
        for (int i = 0; i < 16; i++)
        {
            rows[i] = i;
        }
        var spot = new Engine_ClassicSpotShadows.MaskSpot(5, rows, new Vector3(1f, 2f, 3f), 4f, new Vector3(0f, 0f, 1f), 0.5f);
        var block = new float[8 + 8 * 28];
        Engine_ClassicScreenShadow.PackFable3(block, 0, new Vector2I(1281, 720),
            new Engine_ClassicSpotShadows.MaskFrame(true, new[] { spot }), sun: true);
        AssertThat(block[0]).IsEqual(640f);
        AssertThat(block[1]).IsEqual(360f);
        AssertThat(block[4]).IsEqual(1281f);
        AssertThat(block[6]).IsEqual(1f);
        AssertThat(block[7]).IsEqual(1f);
        AssertThat(block[8 + 15]).IsEqual(15f);
        AssertThat(block[8 + 16 + 3]).IsEqual(4f);
        AssertThat(block[8 + 20 + 3]).IsEqual(0.5f);
        AssertThat(block[8 + 24]).IsEqual(5f);
        // No cascades to read: no sun, however the lights stand.
        Engine_ClassicScreenShadow.PackFable3(block, 0, new Vector2I(1, 1),
            new Engine_ClassicSpotShadows.MaskFrame(true, Array.Empty<Engine_ClassicSpotShadows.MaskSpot>()), sun: false);
        AssertThat(block[0]).IsEqual(1f);
        AssertThat(block[6]).IsEqual(0f);
        AssertThat(block[7]).IsEqual(0f);
    }

    [TestCase]
    public void EachTitleKeepsItsOwnCascadesAndSampler()
    {
        const string declared = "uniform sampler2D ps_g_ScreenShadowMap : hint_default_black, filter_nearest, repeat_disable;";
        Engine_Title was = Engine_Title.Active;
        float scale = Engine_ClassicCascades.RangeScale;
        try
        {
            Engine_ClassicCascades.RangeScale = 2f;
            Engine_Title.Active = Engine_Title.Fable2;
            AssertThat(Engine_ClassicCascades.MapSize).IsEqual(1024);
            AssertThat(Engine_ClassicCascades.Placement(0) == (15f, 100f, 10f)).IsTrue();
            AssertThat(Engine_ClassicCascades.Placement(1) == (35f, 120f, 25f)).IsTrue();
            AssertThat(Engine_ClassicScreenShadow.AdaptFable3Stage(declared)).IsEqual(declared);
            Engine_Title.Active = Engine_Title.Fable3;
            AssertThat(Engine_ClassicCascades.MapSize).IsEqual(512);
            AssertThat(Engine_ClassicCascades.Placement(0) == (30f, 300f, 20f)).IsTrue();
            AssertThat(Engine_ClassicCascades.Placement(1) == (70f, 300f, 50f)).IsTrue();
            AssertThat(Engine_ClassicScreenShadow.AdaptFable3Stage(declared)).Contains("filter_linear, repeat_disable");
        }
        finally
        {
            Engine_Title.Active = was;
            Engine_ClassicCascades.RangeScale = scale;
        }
    }
}
