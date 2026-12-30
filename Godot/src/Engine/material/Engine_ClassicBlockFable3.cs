using System;
using System.Collections.Generic;
using Godot;

namespace Refii.Models;

/// <summary>
/// Fable 3's own material constants for its translated shaders: the five rows of
/// g_StandardMaterialPSConstants (PS c24..c28) and the two of g_FresnelLightingPSConstants
/// (PS c57, c58). Fable 2's block of the same name has four rows with other meanings.
/// </summary>
/// <remarks>
/// The block is the material's own copy at +0xE0, uploaded whole to PS c24..c28 and again from
/// VS c31 (`sub_8220F228`, disc). `sub_82208D70` fills it when the material is made ready and the
/// draw writes the lanes that belong to the owner:
///   row 0  DiffuseColour (+0xA0); w the draw's opacity, 1 for an opaque draw (`sub_8220BD98`)
///   row 1  SpecularColour (+0xB0) x SpecularColourFactor (+0x130); w SpecularPower (+0x134)
///   row 2  EnvironmentMapColour (+0xC0)
///   row 3  +0xD0, whose three lanes the reader sets to SelfIlluminationFactor (`sub_82CEE3C8`)
///   row 4  the owner's tint (item+0x100, `sub_8220D668` 0x8220D700); w the ambient weight, 1
///          (`sub_8221DCD0`)
/// A field the file leaves out keeps the constructor's value (`sub_82CEE200`, and `sub_82CEDE20`
/// for the Fresnel class). The names and offsets are the class maps `sub_82CBB370` and
/// `sub_82CBBFB0`.
///
/// KNOWN GAP: `sub_8220CC60` scales the Fresnel strength by the theme's Fresnel Material Scale and
/// by the owner's distance (theme +896..+904); a material here is shared by its owners, so the
/// strength is the stated one. The theme's defaults leave it unchanged up to 100 m.
/// </remarks>
public static class Engine_ClassicBlockFable3
{
    public const int Rows = 5;

    /// <summary>The five rows for an opaque draw of an untinted owner.</summary>
    public static Vector4[] Standard(MdlMaterial material)
    {
        Vector3 diffuse = Colour(material, "DiffuseColour", Vector3.One);
        Vector3 specular = Colour(material, "SpecularColour", Vector3.Zero) * Number(material, "SpecularColourFactor", 1f);
        Vector3 environment = Colour(material, "EnvironmentMapColour", Vector3.One);
        float selfIllumination = Number(material, "SelfIlluminationFactor", 0f);
        return new[]
        {
            new Vector4(diffuse.X, diffuse.Y, diffuse.Z, 1f),
            new Vector4(specular.X, specular.Y, specular.Z, Number(material, "SpecularPower", 50f)),
            new Vector4(environment.X, environment.Y, environment.Z, 1f),
            new Vector4(selfIllumination, selfIllumination, selfIllumination, 0f),
            Vector4.One,
        };
    }

    /// <summary>The Fresnel class's two rows (`sub_82208E30`): 1/max, min, strength, shininess; then the colour.</summary>
    public static Vector4[] Fresnel(MdlMaterial material)
    {
        Vector3 colour = Colour(material, "FresnelMaterialColour", Vector3.One);
        return new[]
        {
            new Vector4(
                1f / Number(material, "FresnelLightMaxValue", 0.1f),
                Number(material, "FresnelLightMinValue", 0f),
                Number(material, "FresnelLightStrength", 0f),
                Number(material, "FresnelLightShininess", 2f)),
            new Vector4(colour.X, colour.Y, colour.Z, 1f),
        };
    }

    /// <summary>States the rows on a material of any family that reads them.</summary>
    /// <param name="family">The bank family; the repeated family declares fewer rows.</param>
    /// <param name="grass">Its GRASS1 stages declare the first row alone.</param>
    public static void Apply(ShaderMaterial result, MdlMaterial material, string family, bool grass)
    {
        Vector4[] rows = Standard(material);
        int declared = DeclaredRows(family, grass);
        if (declared == 1)
        {
            result.SetShaderParameter("ps_g_StandardMaterialPSConstants", rows[0]);
        }
        else
        {
            SetRows(result, "ps_g_StandardMaterialPSConstants", rows.AsSpan(0, declared));
        }
        // VS c31, read by the tree vertex stages alone: the block's first row.
        result.SetShaderParameter("vs_g_StandardMaterialVSConstants", rows[0]);
        if (material.FresnelClass)
        {
            SetRows(result, "ps_g_FresnelLightingPSConstants", Fresnel(material));
        }
    }

    /// <summary>How many rows of the block a family's pixel stages declare (their constant tables).</summary>
    public static int DeclaredRows(string family, bool grass) =>
        family != Engine_ClassicTokensFable3.Repeated ? Rows : grass ? 1 : 2;

    /// <summary>
    /// g_Colour (PS c48) of an overlay cluster. The register is absolute and other families' frame
    /// constants stand at it, so the overlay stages read this uniform in its place.
    /// </summary>
    public const string OverlayColour = "ps_g_OverlayColour";

    private const string OverlayColourRegister = "xr_const(xr_ps_constants, 48)";

    /// <summary>An overlay cluster's pixel stage reading its colour from <see cref="OverlayColour"/>; any other stage as it is.</summary>
    internal static string AdaptOverlayStage(string pixelEntry, string pixel) =>
        pixelEntry.StartsWith("PSHADER_" + Engine_ClassicTokensFable3.Overlay, StringComparison.Ordinal)
            ? "uniform vec4 " + OverlayColour + " = vec4(1.0);\n" +
              pixel.Replace(OverlayColourRegister, OverlayColour, StringComparison.Ordinal)
            : pixel;

    private static void SetRows(ShaderMaterial result, StringName name, ReadOnlySpan<Vector4> rows)
    {
        var array = new Godot.Collections.Array();
        foreach (Vector4 row in rows)
        {
            array.Add(row);
        }
        result.SetShaderParameter(name, array);
        GC.KeepAlive(array);
    }

    private static Vector3 Colour(MdlMaterial material, string name, Vector3 constructed) =>
        Stated(material, name) is { Length: >= 3 } v ? new Vector3(v[0], v[1], v[2]) : constructed;

    private static float Number(MdlMaterial material, string name, float constructed) =>
        Stated(material, name) is { Length: >= 1 } v ? v[0] : constructed;

    private static float[]? Stated(MdlMaterial material, string name) =>
        material.StatedProperties is { } stated && stated.TryGetValue(name, out float[]? values) ? values : null;
}
