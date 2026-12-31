using System;
using System.Collections.Generic;
using Godot;

namespace Refii.Models;

/// <summary>
/// What Fable 3's translated shaders read of the placement they draw, in one texture array (global
/// `xr_owner_constants`), a row a placement: nine registers of ambient harmonics, its sphere, nine of
/// the baked lamps around it, then eight of the two whose highlights it takes.
/// </summary>
/// <remarks>
/// g_PRTConstants (VS c113..c121) is the owner's order-3 harmonic set, uploaded per draw
/// (`sub_8220D668` 0x8220D738..0x8220D754, disc); the sphere is the one its distance is measured
/// from (`sub_8220D208`). Every placement of a model shares its materials, so the composed stage
/// takes both from here by the instance uniform <see cref="RowUniform"/>. A negative row names a
/// batch: copy i reads the i-th row behind it. Row 0 is no placement's and reads as zeros, which is
/// what the title uploads for an owner without a sample (`unk_83564C50`). The lamps are the pixel
/// stage's g_DynamicSHConstants (Engine_ClassicBakedLamps); the first one's w says there are any.
/// The last eight are its g_SpecularLights, likewise.
///
/// A LAYER IS UPLOADED ALONE. A character's row changes as it walks and a level's thousands of
/// props never do; as one image each step would have sent them all.
/// </remarks>
public static class Engine_ClassicOwnerRows
{
    public static readonly StringName RowUniform = "xr_owner_row";
    private static readonly StringName Global = "xr_owner_constants";

    /// <summary>The composition switch: a stage pair that reads its owner's row.</summary>
    public const string Define = "#define XR_OWNER_ROW_FETCH";

    /// <summary>Texels a row: the nine harmonics, the sphere, the nine of the lamps and the eight of their highlights.</summary>
    public const int Registers = Specular + Refii.Lighting.Engine_ClassicBakedLamps.SpecularRows;

    /// <summary>The first register of the lamps' highlights.</summary>
    public const int Specular = Lamps + Harmonics;

    /// <summary>The first register of the lamps.</summary>
    public const int Lamps = Harmonics + 1;

    public const int Harmonics = Refii.Lighting.LightProbeField.ShCoefficients;

    /// <summary>The layer's shape, as xenos_common.gdshaderinc's xr_owner reads it.</summary>
    private const int Across = 64, Down = 16, RowsPerLayer = Across * Down;

    private const int LayerStep = 4;
    private const int LayerFloats = RowsPerLayer * Registers * 4;

    private static readonly List<float[]> _layers = new();
    private static readonly HashSet<int> _dirty = new();
    private static readonly Dictionary<int, Stack<int>> _free = new();
    private static int _next = 1;
    private static Texture2DArray? _texture;
    private static int _uploadedLayers;
    private static bool _registered;

    /// <summary>Rows handed out so far, for the log.</summary>
    public static int Used => _next - 1;

    /// <summary><paramref name="count"/> consecutive rows, zeros. Main thread.</summary>
    public static int Acquire(int count = 1)
    {
        if (_free.TryGetValue(count, out Stack<int>? sized) && sized.Count != 0)
        {
            return sized.Pop();
        }
        int row = _next;
        _next += count;
        while (_layers.Count * RowsPerLayer < _next)
        {
            _layers.Add(new float[LayerFloats]);
        }
        return row;
    }

    /// <summary>Gives rows back, cleared.</summary>
    public static void Release(int row, int count)
    {
        if (row <= 0 || row + count > _next)
        {
            return;
        }
        for (int r = row; r < row + count; r++)
        {
            Row(r).Clear();
        }
        if (!_free.TryGetValue(count, out Stack<int>? sized))
        {
            _free[count] = sized = new Stack<int>();
        }
        sized.Push(row);
    }

    /// <summary>
    /// Writes one row: the harmonics as (r, g, b, 0) in the file's own order, which is the
    /// registers' (zeros when there are none), the sphere in the model file's axes, the lamps'
    /// harmonics likewise, and <paramref name="specular"/> as it stands (Engine_ClassicBakedLamps.Nearest).
    /// </summary>
    public static void Write(int row, ReadOnlySpan<Vector3> harmonics, Vector4 sphere, ReadOnlySpan<Vector3> lamps = default,
        ReadOnlySpan<Vector4> specular = default)
    {
        if (row <= 0 || row >= _next)
        {
            return;
        }
        Span<float> into = Row(row);
        into.Clear();
        for (int i = 0; i < Harmonics && i < harmonics.Length; i++)
        {
            into[i * 4] = harmonics[i].X;
            into[(i * 4) + 1] = harmonics[i].Y;
            into[(i * 4) + 2] = harmonics[i].Z;
        }
        int s = Harmonics * 4;
        (into[s], into[s + 1], into[s + 2], into[s + 3]) = (sphere.X, sphere.Y, sphere.Z, sphere.W);
        for (int i = 0; i < Harmonics && i < lamps.Length; i++)
        {
            int at = (Lamps + i) * 4;
            (into[at], into[at + 1], into[at + 2]) = (lamps[i].X, lamps[i].Y, lamps[i].Z);
        }
        into[(Lamps * 4) + 3] = lamps.IsEmpty ? 0f : 1f;
        System.Runtime.InteropServices.MemoryMarshal.Cast<Vector4, float>(specular).CopyTo(into[(Specular * 4)..]);
    }

    /// <summary>A row's float4s as they stand, for the tests.</summary>
    internal static Vector4 Read(int row, int register)
    {
        ReadOnlySpan<float> at = _layers[row / RowsPerLayer].AsSpan(Offset(row) + (register * 4), 4);
        return new Vector4(at[0], at[1], at[2], at[3]);
    }

    /// <summary>Where a row starts in its layer's floats: texel ((row mod 64) x 27, row / 64), row by row.</summary>
    private static int Offset(int row)
    {
        return (row % RowsPerLayer) * Registers * 4;
    }

    private static Span<float> Row(int row)
    {
        int layer = row / RowsPerLayer;
        _dirty.Add(layer);
        return _layers[layer].AsSpan(Offset(row), Registers * 4);
    }

    /// <summary>Uploads the layers that changed. Main thread, once a frame.</summary>
    public static void Flush()
    {
        if (_dirty.Count == 0)
        {
            return;
        }
        if (_texture is null || _layers.Count > _uploadedLayers)
        {
            int layers = (_layers.Count + LayerStep - 1) / LayerStep * LayerStep;
            var images = new Godot.Collections.Array<Image>();
            for (int l = 0; l < layers; l++)
            {
                images.Add(ImageOf(l < _layers.Count ? _layers[l] : new float[LayerFloats]));
            }
            var grown = new Texture2DArray();
            Error error = Refii.Textures.Engine_TextureUpload.CreateLayered(grown, images);
            GC.KeepAlive(images);
            if (error != Error.Ok)
            {
                GD.PrintErr($"[classic] no texture for {layers} layers of owner rows: {error}");
                return;
            }
            _texture = grown;
            _uploadedLayers = layers;
            Register();
            RenderingServer.GlobalShaderParameterSet(Global, _texture);
        }
        else
        {
            foreach (int layer in _dirty)
            {
                Image image = ImageOf(_layers[layer]);
                _texture.UpdateLayer(image, layer);
                Refii.Textures.Engine_TextureUpload.RetireTransientImage(image);
            }
        }
        _dirty.Clear();
    }

    /// <summary>A layer on its way out: a walking character sends one several times a second.</summary>
    private static readonly byte[] Upload = new byte[LayerFloats * 4];

    private static Image ImageOf(float[] layer)
    {
        Buffer.BlockCopy(layer, 0, Upload, 0, Upload.Length);
        return Image.CreateFromData(Across * Registers, Down, false, Image.Format.Rgbaf, Upload);
    }

    private static void Register()
    {
        if (_registered)
        {
            return;
        }
        _registered = true;
        foreach (StringName name in Refii.Core.Engine_ServerSyncs.GlobalParameters())
        {
            if (name == Global)
            {
                return;
            }
        }
        RenderingServer.GlobalShaderParameterAdd(Global, RenderingServer.GlobalShaderParameterType.Sampler2Darray, _texture!);
    }

    // ---- the stages ----------------------------------------------------------------------------

    private const string Harmonic = "vs_g_PRTConstants[";
    private const string Strength = "ps_g_FresnelLightingPSConstants[0].z";
    private const string LampConstants = "ps_g_DynamicSHConstants";
    private const string SpecularConstants = "ps_g_SpecularLights";
    private const string PositionLine = "\tPOSITION = XR_D3D_CLIP";

    /// <summary>
    /// A pair composed with <see cref="Define"/>: the vertex stage's harmonics come from the row,
    /// and a pixel stage's Fresnel strength is scaled by the owner's weight
    /// (<see cref="Engine_ClassicFresnelFable3"/>), which the vertex stage works out. A pixel stage's
    /// lamps are read from the row once, and only where the row has any.
    /// </summary>
    internal static void Adapt(ref string vertex, ref string pixel)
    {
        vertex = vertex.Replace($"uniform vec4 {Harmonic}{Harmonics}];", string.Empty, StringComparison.Ordinal);
        for (int i = 0; i < Harmonics; i++)
        {
            vertex = vertex.Replace($"{Harmonic}{i}]", $"xr_owner({i}, INSTANCE_ID)", StringComparison.Ordinal);
        }
        int position = vertex.LastIndexOf(PositionLine, StringComparison.Ordinal);
        if (position < 0)
        {
            return;
        }
        FromRow(ref vertex, ref pixel, LampConstants, Lamps, Harmonics, "v_xr_lamps");
        FromRow(ref vertex, ref pixel, SpecularConstants, Specular, Registers - Specular, "v_xr_shine");
        position = vertex.LastIndexOf(PositionLine, StringComparison.Ordinal);
        if (!pixel.Contains(Strength, StringComparison.Ordinal))
        {
            return;
        }
        // Declared behind the stage's own include, which holds what the statement calls.
        vertex = vertex.Insert(position,
            "\tv_xr_fresnel = xr_fresnel_weight(xr_owner(" + Harmonics + ", INSTANCE_ID), " +
            "XR_GODOT_TO_GUEST_WORLD * MODEL_MATRIX * XR_FILE_TO_MODEL, xr_const(xr_ps_constants, 19).xyz, " +
            "xr_const(xr_vs_constants, XR_VS_HOST_FRESNEL).xyz);\n");
        int body = vertex.IndexOf("void vertex()", StringComparison.Ordinal);
        vertex = vertex.Insert(body, "varying flat float v_xr_fresnel;\n");
        pixel = pixel.Replace(Strength, "(" + Strength + " * v_xr_fresnel)", StringComparison.Ordinal);
    }

    /// <summary>
    /// The pixel stage's array <paramref name="name"/> read from the row's registers behind
    /// <paramref name="first"/>, once, and only where that one's w says the row has any.
    /// </summary>
    private static void FromRow(ref string vertex, ref string pixel, string name, int first, int count, string row)
    {
        string declaration = $"uniform vec4 {name}[{count}];";
        int entry = pixel.IndexOf("void fragment()", StringComparison.Ordinal);
        entry = entry < 0 ? -1 : pixel.IndexOf('{', entry);
        if (entry < 0 || !pixel.Contains(declaration, StringComparison.Ordinal))
        {
            return;
        }
        pixel = pixel.Insert(entry + 1,
            $"\n\tvec4 {name}[{count}];\n\tfor (int lamp = 0; lamp < {count}; lamp++)\n\t{{\n" +
            $"\t\t{name}[lamp] = {row} == 0 ? vec4(0.0) : xr_owner_at({first} + lamp, {row});\n\t}}\n");
        pixel = pixel.Replace(declaration, string.Empty, StringComparison.Ordinal);
        vertex = vertex.Insert(vertex.LastIndexOf(PositionLine, StringComparison.Ordinal),
            $"\t{row} = xr_owner_lamps({first}, INSTANCE_ID);\n");
        vertex = vertex.Insert(vertex.IndexOf("void vertex()", StringComparison.Ordinal), $"varying flat int {row};\n");
    }
}
