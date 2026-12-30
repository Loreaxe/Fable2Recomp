using System;
using System.Collections.Generic;

namespace Refii.Lighting;

/// <summary>
/// What Fable 3's post chain states differently from Fable 2's, for the classic look
/// (Engine_PostFxEffect.Classic): the composite's entry name, its displacement scale, the number
/// format its stages read the scene in, and the depth of field's own passes.
/// </summary>
/// <remarks>
/// THE COMPOSITE (`sub_82C83828`) selects by a dense table, dword_832912F0[64 TONEMAP + 32 SATURATIONMASK
/// + 16 DUSTSTORM_MODE + 8 DUSTSTORM + 4 DISPLACEMENT + 2 DOF + ADDITIVEEFFECTS], into the
/// records at dword_832914F0. Every entry name states all seven axes. Its constants are bound by the
/// names Fable 2 uses and mean the same, except the displacement's (<see cref="DisplacementScale"/>).
///
/// THE SCENE IS READ AS A PACKED NUMBER. Fable 3's DOWNSCALE4 and composite stages take the 7e3 float's
/// raw value (three bits of exponent, seven of mantissa, as one number: exponent + mantissa) and
/// decode it themselves: e = floor(v), m = fract(v), e == 0 ? m / 4 : (1 + m) / 8 * 2^e. No Fable 2
/// stage does. The host's targets hold the decoded colour, so the fetch encodes it back
/// (<see cref="Float10Samplers"/>, <see cref="Float10Glsl"/>).
///
/// THE DEPTH OF FIELD (`sub_82C846B8`) blends by a blurred factor: DEPTH_OF_FIELD_FACTOR from the
/// scene's depth into a quarter target, DOF_DILATE_FILTER over it, then the two depth-aware
/// gaussians; the composite reads it as g_DepthOfFieldFactorSampler beside the blurred scene.
///
/// THE PICTURE GOES OUT THROUGH THE DISPLAY'S RAMP (<see cref="DisplayGlsl"/>), after the composite.
///
/// THE DUST STORM's planes, texture and switch are <see cref="Refii.Models.Engine_ClassicDust"/>'s.
/// </remarks>
public static class Engine_ClassicPostFable3
{
    public const string Composite = "PSHADER_POSTPROCESSINGMATERIAL";
    public const string Downscale4 = "PSHADER_POSTPROCESSING_DOWNSCALE4";
    public const string DofFactor = "PSHADER_POSTPROCESSING_DEPTH_OF_FIELD_FACTOR";
    public const string DofDilate = "PSHADER_POSTPROCESSING_DOF_DILATE_FILTER";
    public const string DofGaussH = "PSHADER_POSTPROCESSING_HORIZONTAL_DOF_GAUSSBLUR";
    public const string DofGaussV = "PSHADER_POSTPROCESSING_VERTICAL_DOF_GAUSSBLUR";

    /// <summary>The largest value the 7e3 format holds: 1.1111111b x 2^4.</summary>
    public const float Float10Max = 31.875f;

    private static readonly string[] None = Array.Empty<string>();
    private static readonly string[] DownscaleSamplers = { "ps_g_TextureSampler" };
    private static readonly string[] CompositeSamplers = { "ps_g_HDRSampler", "ps_g_DepthOfFieldBlurSampler" };

    /// <summary>Fable 3 is the running title.</summary>
    public static bool Active => Refii.Core.Engine_Title.Active == Refii.Core.Engine_Title.Fable3;

    /// <summary>
    /// The composite's entry. Without the tone map the table's depth of field and mask records are
    /// the plain shader's, so only the displacement is named.
    /// </summary>
    public static string CompositeEntry(bool tonemap, bool dof, bool displaced, bool mask,
        bool dust = false, bool dustMultiplies = false) =>
        $"{Composite}_ADDITIVEEFFECTS0_DOF{B(tonemap && dof)}_DISPLACEMENT{B(displaced)}" +
        $"_DUSTSTORM{B(dust)}_DUSTSTORM_MODE{B(dust && dustMultiplies)}_SATURATIONMASK{B(tonemap && mask)}_TONEMAP{B(tonemap)}";

    /// <summary>
    /// g_DisplacementScale (0x82C84040..0x82C8406C): 0.3 over the camera's +0xB8 and +0xBC, which
    /// `sub_8218B7F8` keeps as 2 tan(fov / 2) across and down. A projection's first two diagonal
    /// terms are the reciprocals of those tangents, in either sign convention.
    /// </summary>
    public static (float X, float Y) DisplacementScale(float projectionXx, float projectionYy) =>
        (0.15f * MathF.Abs(projectionXx), 0.15f * MathF.Abs(projectionYy));

    /// <summary>The samplers of a Fable 3 pass whose stage decodes the 7e3 value by hand.</summary>
    public static IReadOnlyList<string> Float10Samplers(string pixelEntry) =>
        pixelEntry == Downscale4 ? DownscaleSamplers
        : pixelEntry.StartsWith(Composite + "_", StringComparison.Ordinal) ? CompositeSamplers
        : None;

    /// <summary>A colour as the 7e3 value a Fable 3 stage decodes (the CPU twin of <see cref="Float10Glsl"/>).</summary>
    public static float Encode(float colour)
    {
        float x = Math.Clamp(colour, 0f, Float10Max);
        if (x < 0.25f)
        {
            return 4f * x;
        }
        float e = MathF.Floor(MathF.Log2(x)) + 3f;
        return e + x * MathF.Pow(2f, 3f - e) - 1f;
    }

    /// <summary>The stages' own decode.</summary>
    public static float Decode(float value)
    {
        float e = MathF.Floor(value), m = value - e;
        return e == 0f ? m * 0.25f : (1f + m) * 0.125f * MathF.Pow(2f, e);
    }

    /// <summary>
    /// The fetch a decoding stage takes: the host's colour encoded as the title's target holds it,
    /// alpha as it is. Follows the helpers, whose fetch it wraps.
    /// </summary>
    public const string Float10Glsl =
        "vec4 xr_float10_encode(vec4 c) {\n" +
        "\tvec3 x = clamp(c.rgb, vec3(0.0), vec3(31.875));\n" +
        "\tvec3 e = floor(log2(max(x, vec3(0.25)))) + 3.0;\n" +
        "\treturn vec4(mix(e + x * exp2(3.0 - e) - 1.0, x * 4.0, lessThan(x, vec3(0.25))), c.a);\n" +
        "}\n" +
        "#define xr_tfetch2D_float10(t, uv, offset) xr_float10_encode(xr_tfetch2D(t, uv, offset))\n";

    /// <summary>
    /// The composite's value as the display shows it. The title's graphics library loads the video
    /// output's gamma ramp for a television (the display type the system reports): it takes the picture
    /// as sRGB, decodes it and encodes it with the BT.709 curve, which has the darker low end — 25 of
    /// 255 goes out as 11, 255 as 255. The original picture is the one behind that ramp.
    /// </summary>
    /// <remarks>
    /// The title's ramp is a table of 1024 steps; the function is stated here without them. The game's
    /// own interface goes through the same ramp in the original; Godot draws it after the composite,
    /// without it.
    /// </remarks>
    public const string DisplayGlsl =
        "vec3 xr_display_encode(vec3 light) {\n" +
        "\treturn mix(light * 4.5, 1.099 * pow(max(light, vec3(0.018)), vec3(0.45)) - 0.099, step(vec3(0.018), light));\n" +
        "}\n";

    /// <summary>What the display shows for a composite value, both 0..1 (the CPU twin of <see cref="DisplayGlsl"/>).</summary>
    public static float DisplayRamp(float value)
    {
        float light = value <= 0.04045f ? value / 12.92f : MathF.Pow((value + 0.055f) / 1.055f, 2.4f);
        return light < 0.018f ? light * 4.5f : 1.099f * MathF.Pow(light, 0.45f) - 0.099f;
    }

    /// <summary>The pixel stage with the named samplers' fetches going through <see cref="Float10Glsl"/>.</summary>
    public static string EncodeFetches(string pixel, IReadOnlyList<string> samplers)
    {
        foreach (string sampler in samplers)
        {
            pixel = pixel.Replace($"xr_tfetch2D({sampler},", $"xr_tfetch2D_float10({sampler},", StringComparison.Ordinal);
        }
        return pixel;
    }

    /// <summary>
    /// The tone-mapping terms Fable 3's theme has no parameter for: its frame setup (disc
    /// `sub_82C85830`) states them as constants. They are not Fable 2's defaults: the white floor is
    /// 0.5 for 0.3, the low percentile 0.01 for 0.001, the colour threshold 0.02 for 0.15. The
    /// percentiles and floors here are the bases <see cref="Engine_PostFxModel"/> scales by the
    /// theme's contrast and contrast clamping, as the title does. The inverse bloom and the overlay
    /// are Fable 2's alone: no strength, no effect.
    /// </summary>
    public static readonly (Refii.Level.ToneMapParam Param, float Value)[] ToneConstants =
    {
        (Refii.Level.ToneMapParam.ExposureSpeed, 0.01f),
        (Refii.Level.ToneMapParam.MinLumPct, 0.01f),
        (Refii.Level.ToneMapParam.AvgLumPct, 0.5f),
        (Refii.Level.ToneMapParam.MaxLumPct, 0.999f),
        (Refii.Level.ToneMapParam.MinLumUpperBound, 0.1f),
        (Refii.Level.ToneMapParam.AvgLumLowerBound, 0.15f),
        (Refii.Level.ToneMapParam.MaxLumLowerBound, 0.5f),
        (Refii.Level.ToneMapParam.InverseBloomThreshold, 0.2f),
        (Refii.Level.ToneMapParam.InverseBloomDarkeningFactor, 0.01f),
        (Refii.Level.ToneMapParam.InverseBloomStrength, 0f),
        (Refii.Level.ToneMapParam.ColourSensitivityThreshold, 0.02f),
        (Refii.Level.ToneMapParam.OverlayScaleU, 0f),
        (Refii.Level.ToneMapParam.OverlayScaleV, 0f),
        (Refii.Level.ToneMapParam.OverlayStrength, 0f),
        (Refii.Level.ToneMapParam.RadialBlurFalloff, 0.87f),
        (Refii.Level.ToneMapParam.RadialBlurMagnification, 0.935f),
        (Refii.Level.ToneMapParam.RadialBlurBlurSize, 1.4f),
        (Refii.Level.ToneMapParam.RadialBlurBlurIntensity, 0.9f),
    };

    /// <summary>
    /// Puts <see cref="ToneConstants"/> into a tone map read from the title's theme block, which holds
    /// zero for them: with the floors and percentiles at zero the statistics never leave zero and the
    /// curve's gain turns every lit pixel white.
    /// </summary>
    public static void StateToneConstants(Refii.Level.ToneMapTheme theme)
    {
        foreach ((Refii.Level.ToneMapParam param, float value) in ToneConstants)
        {
            theme[param] = value;
        }
    }

    private static int B(bool on) => on ? 1 : 0;
}
