namespace Refii.Tests.Lighting;

using System;
using GdUnit4;
using Godot;
using Refii.Level;
using Refii.Lighting;
using static GdUnit4.Assertions;

/// <summary>What Fable 3's classic post chain states differently: names, number format, scales.</summary>
[TestSuite]
public class ClassicPostFable3Tests
{
    [TestCase]
    public void TheCompositeNamesAllSevenAxes()
    {
        AssertThat(Engine_ClassicPostFable3.CompositeEntry(true, false, false, false)).IsEqual(
            "PSHADER_POSTPROCESSINGMATERIAL_ADDITIVEEFFECTS0_DOF0_DISPLACEMENT0_DUSTSTORM0_DUSTSTORM_MODE0_SATURATIONMASK0_TONEMAP1");
        AssertThat(Engine_ClassicPostFable3.CompositeEntry(true, true, true, true)).IsEqual(
            "PSHADER_POSTPROCESSINGMATERIAL_ADDITIVEEFFECTS0_DOF1_DISPLACEMENT1_DUSTSTORM0_DUSTSTORM_MODE0_SATURATIONMASK1_TONEMAP1");
        // Without the tone map only the displacement has a shader of its own.
        AssertThat(Engine_ClassicPostFable3.CompositeEntry(false, true, true, true)).IsEqual(
            "PSHADER_POSTPROCESSINGMATERIAL_ADDITIVEEFFECTS0_DOF0_DISPLACEMENT1_DUSTSTORM0_DUSTSTORM_MODE0_SATURATIONMASK0_TONEMAP0");
    }

    [TestCase]
    public void TheStagesDecodeGivesTheEncodedColourBack()
    {
        foreach (float x in new[] { 0f, 0.001f, 0.1f, 0.2499f, 0.25f, 0.3f, 0.5f, 0.99f, 1f, 1.5f, 2f, 7.9f, 8f, 20f, 31.875f })
        {
            float back = Engine_ClassicPostFable3.Decode(Engine_ClassicPostFable3.Encode(x));
            AssertThat(MathF.Abs(back - x) <= 1e-5f * MathF.Max(1f, x)).IsTrue();
        }
        // The format's ends: nothing negative, nothing past its largest value.
        AssertThat(Engine_ClassicPostFable3.Encode(-1f)).IsEqual(0f);
        AssertThat(Engine_ClassicPostFable3.Decode(Engine_ClassicPostFable3.Encode(1000f)))
            .IsEqual(Engine_ClassicPostFable3.Float10Max);
        // Whole exponents: 0.25 is the first of exponent 1, 1.0 of exponent 3.
        AssertThat(Engine_ClassicPostFable3.Encode(0.25f)).IsEqual(1f);
        AssertThat(Engine_ClassicPostFable3.Encode(1f)).IsEqual(3f);
    }

    [TestCase]
    public void OnlyTheDecodingSamplersAreEncoded()
    {
        string composite = Engine_ClassicPostFable3.CompositeEntry(true, true, false, false);
        const string stage =
            "a = xr_tfetch2D(ps_g_HDRSampler, r0.xy, vec2(0.0)).xyz;\n" +
            "b = xr_tfetch2D(ps_g_DepthOfFieldBlurSampler, r0.xy, vec2(0.0)).xyz;\n" +
            "c = xr_tfetch2D(ps_g_BloomSampler, r0.xy, vec2(0.0)).xyz;\n" +
            "d = xr_tfetch2D_depth(ps_g_DepthSampler, r0.xy, vec2(0.0)).x;\n";
        AssertThat(Engine_ClassicPostFable3.EncodeFetches(stage, Engine_ClassicPostFable3.Float10Samplers(composite))).IsEqual(
            "a = xr_tfetch2D_float10(ps_g_HDRSampler, r0.xy, vec2(0.0)).xyz;\n" +
            "b = xr_tfetch2D_float10(ps_g_DepthOfFieldBlurSampler, r0.xy, vec2(0.0)).xyz;\n" +
            "c = xr_tfetch2D(ps_g_BloomSampler, r0.xy, vec2(0.0)).xyz;\n" +
            "d = xr_tfetch2D_depth(ps_g_DepthSampler, r0.xy, vec2(0.0)).x;\n");
        AssertThat(Engine_ClassicPostFable3.Float10Samplers("PSHADER_POSTPROCESSING_DOWNSCALE4").Count).IsEqual(1);
        AssertThat(Engine_ClassicPostFable3.Float10Samplers("PSHADER_POSTPROCESSING_BRIGHTNESSCUTOFF").Count).IsEqual(0);
        AssertThat(Engine_ClassicPostFable3.Float10Samplers("PSHADER_POSTPROCESSING_HORIZONTAL_DOF_GAUSSBLUR").Count).IsEqual(0);
    }

    [TestCase]
    public void TheDisplacementScaleFollowsTheFieldOfView()
    {
        // 90 degrees down at 16:9: 2 tan = 2 down, 2 x 16/9 across.
        (float x, float y) = Engine_ClassicPostFable3.DisplacementScale(9f / 16f, -1f);
        AssertThat(MathF.Abs(x - 0.3f / (2f * 16f / 9f)) < 1e-6f).IsTrue();
        AssertThat(MathF.Abs(y - 0.15f) < 1e-6f).IsTrue();
    }

    [TestCase]
    public void TheBackgroundTakesTheSameBakeCoordinateAsThePatches()
    {
        Vector4 uv = Engine_LevelBakedLighting.Fable3LightmapUvFactor(513, 257, 0.5f);
        var origin = new Vector2(-32f, 64f);
        (Vector2 from, Vector2 factor) = Engine_LevelBakedLighting.Fable3BackgroundLightmap(origin, uv);
        var at = new Vector2(100f, 90f);
        Vector2 patch = ((at - origin) * new Vector2(uv.X, uv.Y)) + new Vector2(uv.Z, uv.W);
        AssertThat(((at - from) * factor - patch).Length() < 1e-5f).IsTrue();
        (_, Vector2 none) = Engine_LevelBakedLighting.Fable3BackgroundLightmap(origin, Vector4.Zero);
        AssertThat(none).IsEqual(Vector2.Zero);
    }

    /// <summary>
    /// The theme block holds zero where Fable 3 has no parameter. With the floors and percentiles at
    /// zero the curve's gain made the whole picture white.
    /// </summary>
    [TestCase]
    public void TheToneTermsWithoutAParameterAreTheTitlesConstants()
    {
        var theme = new ToneMapTheme();
        for (int field = 0; field < theme.V.Length; field++)
        {
            theme.V[field] = 0f;
            theme.Present[field] = true;
        }
        theme[ToneMapParam.MiddleGray] = 0.37f;
        theme[ToneMapParam.Contrast] = 0.4f;
        Engine_ClassicPostFable3.StateToneConstants(theme);
        AssertThat(theme[ToneMapParam.MaxLumLowerBound]).IsEqual(0.5f);
        AssertThat(theme[ToneMapParam.MinLumPct]).IsEqual(0.01f);
        AssertThat(theme[ToneMapParam.MaxLumPct]).IsEqual(0.999f);
        AssertThat(theme[ToneMapParam.ExposureSpeed]).IsEqual(0.01f);
        // What the theme states stays the theme's.
        AssertThat(theme[ToneMapParam.MiddleGray]).IsEqual(0.37f);
        AssertThat(theme[ToneMapParam.Contrast]).IsEqual(0.4f);
    }

    /// <summary>
    /// The contrast enhancement keeps the cumulative histogram inside a band around the ramp. In both
    /// titles the band's half-width is max(p99, 0.2) times the theme's maximum deviation. Divided by
    /// the 256 or more bins it closed, and the contrast enhancement had no effect.
    /// </summary>
    [TestCase]
    public void TheClassicContrastBandIsNotDividedByTheBins()
    {
        string reduce = RepoSourceHelper.ReadGodotFile("src/Engine/Lighting/fable_postfx_reduce.glsl");
        int modern = reduce.IndexOf("s_scalar[1] = (max(eff_p99, 0.2) * params.contrast.z) / s_scalar[2];", StringComparison.Ordinal);
        int classic = reduce.IndexOf("s_scalar[1] = max(state.v[S_SM_P99], 0.2) * params.contrast.z;", StringComparison.Ordinal);
        int stored = reduce.IndexOf("state.v[S_CDF_DEV_SCALE] = s_scalar[1];", StringComparison.Ordinal);
        AssertThat(modern).IsGreater(0);
        AssertThat(classic).IsGreater(modern);
        AssertThat(stored).IsGreater(classic);
        AssertThat(reduce.Substring(modern, classic - modern).Contains("if (params.reserved1.z > 0.5)", StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>
    /// The composite goes out through the television ramp the title's graphics library loads: sRGB
    /// decoded, BT.709 encoded. The ends stay, the low end is darker, and the order is kept.
    /// </summary>
    [TestCase]
    public void TheCompositeGoesOutThroughTheDisplaysRamp()
    {
        AssertThat(Engine_ClassicPostFable3.DisplayRamp(0f)).IsEqual(0f);
        AssertThat(Engine_ClassicPostFable3.DisplayRamp(1f)).IsEqualApprox(1f, 1e-4f);
        AssertThat(MathF.Round(255f * Engine_ClassicPostFable3.DisplayRamp(25f / 255f))).IsEqual(11f);
        AssertThat(MathF.Round(255f * Engine_ClassicPostFable3.DisplayRamp(108f / 255f))).IsEqual(94f);
        for (int i = 1; i < 256; i++)
        {
            float before = Engine_ClassicPostFable3.DisplayRamp((i - 1) / 255f), here = Engine_ClassicPostFable3.DisplayRamp(i / 255f);
            AssertThat(here > before && here <= (i / 255f) + 1e-4f).IsTrue();
        }
        string classic = RepoSourceHelper.ReadGodotFile("src/Engine/Lighting/Engine_PostFxEffect.Classic.cs");
        AssertThat(classic.Contains("Engine_ClassicPostFable3.Active ? CompositeStoreFable3 : CompositeStore", StringComparison.Ordinal)).IsTrue();
    }
}
