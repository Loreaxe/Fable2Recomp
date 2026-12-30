using System;

namespace Refii.Models;

/// <summary>
/// How strongly Fable 3's Fresnel materials glow at their edges: the theme's scale, and its fade
/// with the owner's distance.
/// </summary>
/// <remarks>
/// `sub_8220CC60` (disc) works a draw's strength out as
///   end    = max(1, Fresnel Material Distance Falloff End)
///   range  = max(1, end - Falloff Start)
///   weight = saturate((end - distance) / range) x Fresnel Material Scale
/// from the theme's +896, +900 and +904, and `sub_82208E30` multiplies the material's own
/// FresnelLightStrength by it. The distance is from the eye to the owner's sphere, less its radius
/// (`sub_8220D208` 0x8220D270..0x8220D2C8). The defaults (1, 100, 100) leave the strength whole up
/// to 99 m. A weight of nothing clears g_DoFresnelLighting (`sub_8220F300`); here the term is
/// multiplied by it, which comes to the same.
///
/// The three theme values are the frame's (a host register); the distance is worked out in the
/// vertex stage, so each half of a split screen measures from its own eye.
/// </remarks>
public static class Engine_ClassicFresnelFable3
{
    /// <summary>The host's vertex register, XR_VS_HOST_FRESNEL in xenos_common.gdshaderinc.</summary>
    public const int Register = 201;

    /// <summary>(end, 1 / range, scale), as the shader takes them.</summary>
    public static (float End, float InverseRange, float Scale) Falloff(float scale, float start, float end)
    {
        float last = MathF.Max(1f, end);
        return (last, 1f / MathF.Max(1f, last - start), scale);
    }

    /// <summary>The weight at <paramref name="distance"/> metres: xr_fresnel_weight's last line.</summary>
    internal static float Weight((float End, float InverseRange, float Scale) falloff, float distance) =>
        Math.Clamp((falloff.End - distance) * falloff.InverseRange, 0f, 1f) * falloff.Scale;

    /// <summary>This frame's register, from the theme.</summary>
    public static (float End, float InverseRange, float Scale) Current() => Falloff(
        Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.FresnelScale),
        Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.FresnelFalloffStart),
        Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.FresnelFalloffEnd));
}
