using System;
using System.Collections.Generic;

namespace Refii.Models;

/// <summary>
/// The occlusion baked into every vertex of a Fable 3 model, for its translated stages: the
/// position's w, 0 (shut in) to 1 (open).
/// </summary>
/// <remarks>
/// THE TITLE'S RULE. The standard, tree, repeated and overlay vertex stages pass the position's w
/// on, and the draw multiplies its ambient and its sun by it, raised to the theme's
/// AMBIENT_OCCLUSION_CONTRAST (g_AOContrast). Fable 2 keeps other things in the same lane: the
/// cluster offset of a transfer-lit vertex and the u of a repeated mesh, which is what the
/// translator writes there for both titles (its `godotVertexInput`), so the stage is put right here.
///
/// CUSTOM3.x HOLDS THE SHADE, 1 - occlusion. A surface without the channel reads zero there and
/// must stand open: read as the occlusion itself it was black under every light.
/// </remarks>
public static class Engine_ClassicOcclusionFable3
{
    private static readonly string[] Families =
    {
        "VSHADER_" + Engine_ClassicTokensFable3.Standard,
        "VSHADER_" + Engine_ClassicTokensFable3.Tree + "_",
        "VSHADER_" + Engine_ClassicTokensFable3.Repeated,
        "VSHADER_" + Engine_ClassicTokensFable3.Overlay,
    };

    /// <summary>The position as the translator writes it: transfer-lit, repeated, and any other mesh's.</summary>
    private static readonly string[] Translated =
    {
        "vec4(xr_file_pos(VERTEX), CUSTOM3.x)",
        "vec4(xr_file_pos(VERTEX), UV.x)",
        "vec4(xr_file_pos(VERTEX), 1.0)",
    };

    private const string Occluded = "vec4(xr_file_pos(VERTEX), 1.0 - CUSTOM3.x)";

    /// <summary>The stage with the baked occlusion in its position's w; any other stage as it is.</summary>
    internal static string AdaptStage(string vertexEntry, string vertex)
    {
        if (!Engine_ClassicTokensFable3.Active ||
            !Array.Exists(Families, family => vertexEntry.StartsWith(family, StringComparison.Ordinal)))
        {
            return vertex;
        }
        foreach (string position in Translated)
        {
            vertex = vertex.Replace(position, Occluded, StringComparison.Ordinal);
        }
        return vertex;
    }

    /// <summary>
    /// CUSTOM3 for the emitted vertices named by <paramref name="sourceVertices"/>: the shade in x of
    /// four floats. False when a vertex is not in a layout whose position has a w.
    /// </summary>
    public static bool TryShade(byte[] data, MdlInfo info, int[] sourceVertices, out float[] shade)
    {
        shade = Array.Empty<float>();
        data = info.Body ?? data;
        IReadOnlyList<MdlMeshBuffer> buffers = info.MeshBuffers;
        if (sourceVertices.Length == 0 || buffers.Count == 0)
        {
            return false;
        }
        var starts = new int[buffers.Count + 1];
        for (int b = 0; b < buffers.Count; b++)
        {
            starts[b + 1] = starts[b] + (int)buffers[b].VertexCount;
        }
        var lanes = new float[sourceVertices.Length * 4];
        int at = 0;
        for (int v = 0; v < sourceVertices.Length; v++)
        {
            int source = sourceVertices[v];
            if (source < 0 || source >= starts[^1])
            {
                return false;
            }
            while (source >= starts[at + 1])
            {
                at++;
            }
            while (source < starts[at])
            {
                at--;
            }
            MdlMeshBuffer part = buffers[at];
            int stride = part.IsEngineSkinned ? 28 : Engine_MdlTreeStreams.IsTreeLayout(part) ? 36 : part.IsEngineRigid ? 20 : 0;
            int vertex = part.VertexOffset + ((source - starts[at]) * stride);
            if (stride == 0 || part.SharesLod0Vertices || vertex + 8 > data.Length)
            {
                return false;
            }
            lanes[v * 4] = Shade(MdlReader.HalfToFloat((ushort)((data[vertex + 6] << 8) | data[vertex + 7])));
        }
        shade = lanes;
        return true;
    }

    /// <summary>
    /// The same for a cloth block's own vertices, which state their w as a float each and are drawn
    /// in the block's order. Empty when the block states none.
    /// </summary>
    public static float[] ShadeOfCloth(byte[] payload, MdlClothBlock block)
    {
        int count = (int)block.SimVertexCount;
        if (block.PositionWOffset <= 0 || block.PositionWOffset + ((long)count * 4) > payload.Length)
        {
            return Array.Empty<float>();
        }
        var lanes = new float[count * 4];
        for (int v = 0; v < count; v++)
        {
            lanes[v * 4] = Shade(BitConverter.Int32BitsToSingle((int)MdlReader.ReadU32BE(payload, block.PositionWOffset + (v * 4))));
        }
        return lanes;
    }

    /// <summary>A few vertices state a hair over 1; anything that is no number stands open.</summary>
    private static float Shade(float occlusion) => float.IsNaN(occlusion) ? 0f : 1f - Math.Clamp(occlusion, 0f, 1f);
}
