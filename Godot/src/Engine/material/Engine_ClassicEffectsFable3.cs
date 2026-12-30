using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Godot;

namespace Refii.Models;

/// <summary>
/// What Fable 3's particle, trail and decal stages read of the draw they belong to, by names of the
/// host's own.
/// </summary>
/// <remarks>
/// WHY. The title keeps these constants in fixed registers which differ from one stage to the next,
/// so none of them is a uniform the host could name, and none belongs to the frame. Unset they are
/// zero: every particle is multiplied by a user colour of nothing, and every decal by an opacity of
/// nothing.
///
/// PARTICLES AND TRAILS. The draw states, per group (`sub_82C88998`, `sub_82C88EA0`): its colour and
/// alpha (R+384), its internal scattering (R+400), the haze between it and the eye (an extinction and
/// a colour, both one unless the group asks for haze, R+404), and how its colour counts as opacity:
/// by brightness for a group blended ONE or ZERO, else by alpha. The displacement stage has its camera
/// in registers of its own.
///
/// DECALS (`sub_82273AA0`). The vertex register holds the light the probes give where the decal lies
/// (added to the lamps') and its opacity, half its remaining life in seconds and one at most; the
/// pixel register its fade with distance.
///
/// KNOWN GAP: a group that asks for haze (R+404) is drawn without it.
/// </remarks>
public static class Engine_ClassicEffectsFable3
{
    internal const string Colour = "xr_effect_colour", Scattering = "xr_effect_scattering";
    internal const string HazeColour = "xr_effect_haze_colour", HazeExtinction = "xr_effect_haze_extinction", Opacity = "xr_effect_opacity";
    internal const string DecalLight = "xr_decal_light_alpha", DecalFade = "xr_decal_distance_alpha";

    /// <summary>Made when a material is first written: the stages' text needs no engine.</summary>
    private static class Names
    {
        public static readonly StringName Colour = Engine_ClassicEffectsFable3.Colour, Scattering = Engine_ClassicEffectsFable3.Scattering,
            Opacity = Engine_ClassicEffectsFable3.Opacity, DecalLight = Engine_ClassicEffectsFable3.DecalLight,
            DecalFade = Engine_ClassicEffectsFable3.DecalFade;
    }

    /// <summary>Each host uniform and the value a draw that states nothing has.</summary>
    private static readonly Dictionary<string, string> Defaults = new(StringComparer.Ordinal)
    {
        [Colour] = "vec4(1.0)",
        [Scattering] = "vec4(0.0)",
        [HazeColour] = "vec4(1.0)",
        [HazeExtinction] = "vec4(1.0)",
        [Opacity] = "vec4(0.0, 0.0, 0.0, 1.0)",
        [DecalLight] = "vec4(0.0, 0.0, 0.0, 1.0)",
        [DecalFade] = "vec4(1.0)",
    };

    private const string Particle = "PSHADER_PARTICLEMATERIAL_";

    /// <summary>
    /// The particle stages' registers (haze colour, haze extinction, opacity), from each stage's own
    /// constant table, by what follows the family in its name.
    /// </summary>
    private static readonly Dictionary<string, (int Colour, int Extinction, int Opacity)> ParticleRegisters = new(StringComparer.Ordinal)
    {
        ["ANIM0_BLEND0_DEPTH0_ATLASED0"] = (48, 77, 78),
        ["ANIM0_BLEND0_DEPTH0_ATLASED1"] = (77, 78, 79),
        ["ANIM0_BLEND0_DEPTH1_ATLASED0"] = (77, 78, 79),
        ["ANIM0_BLEND0_DEPTH1_ATLASED1"] = (78, 79, 69),
        ["ANIM0_BLEND1_DEPTH0_ATLASED0"] = (78, 79, 69),
        ["ANIM0_BLEND1_DEPTH0_ATLASED1"] = (69, 70, 71),
        ["ANIM0_BLEND1_DEPTH1_ATLASED0"] = (79, 69, 70),
        ["ANIM0_BLEND1_DEPTH1_ATLASED1"] = (70, 71, 59),
        ["ANIM0_BLEND2_DEPTH0_ATLASED0"] = (78, 79, 69),
        ["ANIM0_BLEND2_DEPTH0_ATLASED1"] = (131, 78, 79),
        ["ANIM0_BLEND2_DEPTH1_ATLASED0"] = (79, 69, 70),
        ["ANIM0_BLEND2_DEPTH1_ATLASED1"] = (78, 79, 69),
        ["ANIM0_BLEND3_DEPTH0_ATLASED0"] = (78, 79, 69),
        ["ANIM0_BLEND3_DEPTH0_ATLASED1"] = (78, 79, 69),
        ["ANIM0_BLEND3_DEPTH1_ATLASED0"] = (79, 69, 70),
        ["ANIM0_BLEND3_DEPTH1_ATLASED1"] = (79, 69, 70),
        ["ANIM1_BLEND0_DEPTH0_ATLASED0"] = (78, 79, 69),
        ["ANIM1_BLEND0_DEPTH1_ATLASED0"] = (79, 69, 70),
        ["ANIM1_BLEND1_DEPTH0_ATLASED0"] = (79, 71, 59),
        ["ANIM1_BLEND1_DEPTH1_ATLASED0"] = (71, 59, 56),
        ["ANIM1_BLEND2_DEPTH0_ATLASED0"] = (79, 59, 56),
        ["ANIM1_BLEND2_DEPTH1_ATLASED0"] = (59, 56, 10),
        ["ANIM1_BLEND3_DEPTH0_ATLASED0"] = (79, 69, 70),
        ["ANIM1_BLEND3_DEPTH1_ATLASED0"] = (69, 70, 71),
    };

    private static readonly Regex VertexRead = new(
        @"XR_VS_CONST\((\d+), xr_const\(xr_vs_constants, \1\)\)|xr_const\(xr_vs_constants, (\d+)\)", RegexOptions.CultureInvariant);
    private static readonly Regex PixelRead = new(@"xr_const\(xr_ps_constants, (\d+)\)", RegexOptions.CultureInvariant);

    /// <summary>The stage pair reading the draw's constants by name; any other pair, and Fable 2's, as they are.</summary>
    internal static void AdaptStages(string vertexEntry, string pixelEntry, ref string vertex, ref string pixel)
    {
        if (!Engine_ClassicTokensFable3.Active)
        {
            return;
        }
        Engine_ClassicRegisters.VsMap frame = Engine_ClassicRegisters.Active.Vs;
        switch (vertexEntry)
        {
            case "FACE_ME_VERTEX_SHADER":
            case "TRAILS_VERTEX_SHADER":
            case "DOUBLE_TRAILS_VERTEX_SHADER":
                vertex = Named(vertex, VertexRead, r => r switch { 96 => Scattering, 115 => Colour, _ => null });
                break;
            case "FACE_ME_DISPLACEMENT_VERTEX_SHADER":
                vertex = Named(vertex, VertexRead, r => r switch
                {
                    114 => Colour,
                    115 => Register(frame.CameraUpVector),
                    99 => Register(frame.CameraRightVector),
                    8 => Register(frame.CameraPosition),
                    _ => null,
                });
                break;
            case "VSHADER_DECAL":
                vertex = Named(vertex, VertexRead, r => r == 8 ? DecalLight : null);
                break;
        }
        if (pixelEntry == "PSHADER_DECAL")
        {
            pixel = Named(pixel, PixelRead, r => r == 48 ? DecalFade : null);
        }
        else if (pixelEntry.StartsWith(Particle, StringComparison.Ordinal) &&
            ParticleRegisters.TryGetValue(pixelEntry[Particle.Length..], out var at))
        {
            pixel = Named(pixel, PixelRead, r =>
                r == at.Colour ? HazeColour : r == at.Extinction ? HazeExtinction : r == at.Opacity ? Opacity : null);
        }
    }

    private static string Register(int register) => string.Create(CultureInfo.InvariantCulture,
        $"XR_VS_CONST({register}, xr_const(xr_vs_constants, {register}))");

    /// <summary>The text with the reads <paramref name="name"/> knows replaced, and the uniforms it then reads.</summary>
    private static string Named(string text, Regex reads, Func<int, string?> name)
    {
        var used = new SortedSet<string>(StringComparer.Ordinal);
        text = reads.Replace(text, m =>
        {
            Group digits = m.Groups[1].Success ? m.Groups[1] : m.Groups[2];
            string? to = name(int.Parse(digits.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture));
            if (to is not null && Defaults.ContainsKey(to))
            {
                used.Add(to);
            }
            return to ?? m.Value;
        });
        var declared = new StringBuilder();
        foreach (string uniform in used)
        {
            declared.Append("uniform vec4 ").Append(uniform).Append(" = ").Append(Defaults[uniform]).Append(";\n");
        }
        return declared.Append(text).ToString();
    }

    /// <summary>g_IntensityToAlpha: a group blended ONE or ZERO is as opaque as it is bright.</summary>
    internal static Vector4 OpacityOf(int sourceBlend) => sourceBlend is 1 or 2
        ? new Vector4(0.21267f, 0.71516f, 0.07217f, 0f) : new Vector4(0f, 0f, 0f, 1f);

    /// <summary>
    /// The group's constants on its material. <paramref name="scattering"/> is the bridge's: one more
    /// than the group's own, zero from a bridge that states neither it nor the colour.
    /// </summary>
    internal static void Send(ShaderMaterial material, Vector4 colour, float scattering, int sourceBlend)
    {
        if (!Engine_ClassicTokensFable3.Active)
        {
            return;
        }
        bool stated = scattering >= 1f;
        material.SetShaderParameter(Names.Colour, stated ? colour : Vector4.One);
        material.SetShaderParameter(Names.Scattering, new Vector4(stated ? scattering - 1f : 0f, 0f, 0f, 0f));
        material.SetShaderParameter(Names.Opacity, OpacityOf(sourceBlend));
    }

    /// <summary>
    /// The probes' light where a decal lies: the title weighs the sample's first four coefficients by
    /// one fixed direction (`sub_82CD1388`, its table at 0x820E8770). Black where no cell holds it.
    /// </summary>
    internal static Vector3 DecalProbeLight(ReadOnlySpan<Vector3> harmonics) => harmonics.Length < 4
        ? Vector3.Zero
        : (harmonics[0] * 0.22093952f) - (harmonics[1] * 0.28780755f) + (harmonics[2] * 0.0025183179f) + (harmonics[3] * 0.011331215f);

    /// <summary>A decal's light, taken once where it was placed, on its material.</summary>
    internal static void SendDecalLight(ShaderMaterial material, Vector3 godotPosition)
    {
        if (!Engine_ClassicTokensFable3.Active)
        {
            return;
        }
        Vector3[]? sample = Refii.Lighting.Engine_LevelBakedLighting.CurrentProbes is { HasCells: true } probes
            ? probes.Sample(new Vector3(godotPosition.X, godotPosition.Z, godotPosition.Y)).Harmonics
            : null;
        Vector3 light = DecalProbeLight(sample);
        // The life the host's decals have is without end, so the opacity is one.
        material.SetShaderParameter(Names.DecalLight, new Vector4(light.X, light.Y, light.Z, 1f));
    }

    /// <summary>A decal's fade with distance on its material.</summary>
    internal static void SendDecalFade(ShaderMaterial material, float fade)
    {
        if (Engine_ClassicTokensFable3.Active)
        {
            material.SetShaderParameter(Names.DecalFade, new Vector4(fade, 0f, 0f, 0f));
        }
    }
}
