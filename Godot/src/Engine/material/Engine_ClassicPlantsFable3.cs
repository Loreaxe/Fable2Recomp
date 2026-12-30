using System;
using System.Text.RegularExpressions;
using Refii.Core;

namespace Refii.Models;

/// <summary>
/// What Fable 3's tree and plant stages read that Fable 2's do not: the theme's leaf translucency,
/// and the bake of the ground under a plant.
/// </summary>
/// <remarks>
/// TRANSLUCENCY. g_TreeTranslucencyFactor scales the sun a canopy lets through towards the eye. Its
/// register is c43, or c113 in the stages with a vertex lightmap, and both are absolute: c43 is the
/// particles' camera position in the frame's block and c113 the flicker, so a leaf took the eye's x
/// for its factor, white where that is positive and black where it is not. The title states it per
/// draw (`sub_822016A0`): the theme's "Tree Mesh Translucency Factor", or "Tree Billboard
/// Translucency Factor" for a draw into the far-tree atlas. The stages here read it from a host
/// register, and the atlas's own row holds the second value (Engine_ClassicBillboards).
///
/// NO COLOUR AT ALL. The transfer-lit canopy stages add a colour of zero raised to a power to the
/// ambient. The title's compiler folded the logarithm of that zero to minus infinity, and the stage
/// takes two to its power: nothing, on the console. A PC driver answers no number there, and the
/// ambient of the whole canopy with it: black leaves, and white tips where the bloom spread it. A
/// finite exponent far below any colour gives the same zero everywhere.
///
/// GROUND BAKE. The two fetches of a repeated vertex stage, s17 the light and s16 (red, green, blue)
/// = (low, occlusion, high), become the instance colour Refii.Lighting.Engine_ClassicGroundBake
/// wrote. The light already holds (blue x 31 + red), so the fetch that carried it answers 1.
/// </remarks>
public static class Engine_ClassicPlantsFable3
{
    /// <summary>The host's vertex register, after XR_VS_HOST_FRESNEL.</summary>
    internal const int TranslucencyRegister = 202;

    private const string TranslucencyRead = "xr_const(xr_vs_constants, 202)";

    /// <summary>The theme parameters' byte offsets and their constructed value (`sub_82C416B8`, `sub_82C7F8D0`).</summary>
    public const int TreeMeshTranslucency = 908, TreeBillboardTranslucency = 912;

    /// <summary>Minus infinity as the translator writes it, and minus a million.</summary>
    private const string LogOfZero = "0xFF800000u", FarBelowZero = "0xC9742400u";

    private const string Tree = "VSHADER_TREEMATERIAL_";
    private const string Repeated = "VSHADER_REPEATEDMATERIAL_";

    /// <summary>
    /// The instance colour of a batch, or a lone copy's uniform (Engine_ClassicTransfer): w its
    /// occlusion, above zero when stated.
    /// </summary>
    internal const string Defines =
        "instance uniform vec4 xr_repeated_bake = vec4(0.0);\n" +
        "#define XR_GROUND_BAKE(c) (xr_repeated_bake.w > 0.0 ? xr_repeated_bake : (c))";

    private static readonly Regex LightFetch = new(@"xr_tfetch2D\(vs_s17, r\d+\.[xyzw]{2}, vec2\([^()]*\)\)\.xyz", RegexOptions.CultureInvariant);
    private static readonly Regex IntensityFetch = new(@"xr_tfetch2D\(vs_s16, r\d+\.[xyzw]{2}, vec2\([^()]*\)\)\.xyz", RegexOptions.CultureInvariant);

    /// <summary>This frame's factor for a tree drawn in the world, or into the far-tree atlas.</summary>
    internal static float Translucency(bool atlas) =>
        Engine_ClassicThemeFable3.Param(atlas ? TreeBillboardTranslucency : TreeMeshTranslucency);

    /// <summary>The vertex stage reading both from where the host keeps them; any other stage as it is.</summary>
    internal static string AdaptStage(string vertexEntry, string vertex, string defines)
    {
        if (!Engine_ClassicTokensFable3.Active)
        {
            return vertex;
        }
        if (vertexEntry.StartsWith(Tree, StringComparison.Ordinal) && vertexEntry.EndsWith("_TRUNK0", StringComparison.Ordinal))
        {
            string register = vertexEntry.Contains("_AMB1_", StringComparison.Ordinal) ? "113" : "43";
            return vertex.Replace("xr_const(xr_vs_constants, " + register + ")", TranslucencyRead, StringComparison.Ordinal)
                .Replace(LogOfZero, FarBelowZero, StringComparison.Ordinal);
        }
        if (vertexEntry.StartsWith(Repeated, StringComparison.Ordinal) && defines.Contains("XR_GROUND_BAKE", StringComparison.Ordinal))
        {
            vertex = LightFetch.Replace(vertex, "XR_GROUND_BAKE(COLOR).rgb");
            return IntensityFetch.Replace(vertex, "vec3(1.0, XR_GROUND_BAKE(COLOR).a, 0.0)");
        }
        return vertex;
    }
}
