using System;
using Godot;
using Refii.Lighting;
using Refii.Models;

namespace Refii.Level;

/// <summary>
/// Fable 3's water on its own shaders: the patches of a .water body, and the ocean to the horizon.
/// </summary>
/// <remarks>
/// ONE PASS, OPAQUE. The Water Layer (`sub_82251C30`, after `sub_8227A3D8` resolved the scene) draws
/// every patch with VERTEX_SHADER_WATER and PIXEL_SHADER_WATER, or PIXEL_SHADER_WATER_MISTED while
/// the patch is in a mist volume (`sub_8223EF80`, 0x8223F0E4..0x8223F118), then the lowest ocean once
/// with VERTEX_SHADER_OCEAN_WATER and PIXEL_SHADER_OCEAN_WATER (`sub_821A9EB0`), which has no misted
/// form. There is no blended fringe: the patch stage discards where the mask is above one half and
/// fades by depth itself. Here both are transparent materials that write depth, because the scene's
/// colour and depth are only readable from one.
///
/// THE EIGHT ROWS (g_WaterConstantParams, c120) come from the theme alone (`sub_821A1158`) and are
/// the frame's, not a body's: every water surface moves by one pair of phases. The refraction is the
/// EXPOSED scene, which the stage divides by c20.w itself; it reads it as the packed 7e3 value
/// (Engine_ClassicPostFable3) and the depth beside it, both point sampled and clamped.
/// </remarks>
public static partial class Engine_ClassicWater
{
    private const string Fable3VertexEntry = "res://src/Engine/level/water/classic_water_fable3_vertex.gdshaderinc";
    internal const string Fable3PatchEntry = "PIXEL_SHADER_WATER";
    internal const string Fable3MistedEntry = "PIXEL_SHADER_WATER_MISTED";
    internal const string Fable3OceanVertexEntry = "VERTEX_SHADER_OCEAN_WATER";
    internal const string Fable3OceanEntry = "PIXEL_SHADER_OCEAN_WATER";

    /// <summary>Rows of g_WaterConstantParams.</summary>
    internal const int Fable3Rows = 8;

    // The title culls the patches' and the ocean's undersides (cull state 6 and 2). Both faces are
    // drawn here, as in Fable 2's pass.
    private const string Fable3RenderMode = "unshaded, cull_disabled, blend_mix, depth_draw_always, fog_disabled";

    private const string RefractionSampler = "ps_g_RefractionSampler";
    private const string RefractionDepthSampler = "ps_g_RefractionDepthSampler";

    private static readonly string Fable3Defines =
        "#define XR_ALPHA_OUT(a) 1.0\n" + Engine_ClassicShaders.ViewSampler(ReflectionSampler);

    private static bool Fable3 => Engine_ClassicTokensFable3.Active;

    /// <summary>The two waves' offsets, in the lanes of row 0.</summary>
    private static Vector4 _wavePhases;
    private static readonly Vector4[] _fable3Rows = new Vector4[Fable3Rows];
    private static readonly float[] _fable3Floats = new float[Fable3Rows * 4];
    private static readonly StringName WaterHeightName = "vs_g_WaterHeight";

    /// <summary>
    /// The water stages as Godot can run them: the colour of the resolved scene packed as the stage
    /// decodes it, and the depth beside it Godot's own depth buffer, whose reversed value is what the
    /// title resolves. Any other stage is returned as it is.
    /// </summary>
    internal static string AdaptFable3Stage(string pixelEntry, string pixel)
    {
        if (pixelEntry is not (Fable3PatchEntry or Fable3MistedEntry or Fable3OceanEntry))
        {
            return pixel;
        }
        pixel = pixel
            .Replace("uniform sampler2D " + RefractionDepthSampler + " : hint_default_black;",
                "uniform sampler2D " + RefractionDepthSampler + " : hint_depth_texture, filter_nearest, repeat_disable;",
                StringComparison.Ordinal)
            .Replace("uniform sampler2D " + RefractionSampler + " : hint_screen_texture, filter_linear, repeat_disable;",
                "uniform sampler2D " + RefractionSampler + " : hint_screen_texture, filter_nearest, repeat_disable;",
                StringComparison.Ordinal)
            .Replace("xr_tfetch2D_screen(" + RefractionSampler + ",", "xr_tfetch2D_screen_float10(" + RefractionSampler + ",",
                StringComparison.Ordinal);
        // The helpers follow the include that declares the fetches they wrap.
        const string include = "#include \"res://src/Engine/material/xenos_common.gdshaderinc\"\n";
        int at = pixel.IndexOf(include, StringComparison.Ordinal);
        return at < 0 ? pixel : pixel.Insert(at + include.Length,
            Engine_ClassicPostFable3.Float10Glsl +
            "#define xr_tfetch2D_screen_float10(t, uv, offset) xr_float10_encode(xr_tfetch2D_screen(t, uv, offset))\n");
    }

    /// <summary>
    /// The eight rows from the theme <paramref name="theme"/> (by word), as `sub_821A1158` fills
    /// them: the wave offsets, moved on by <paramref name="dt"/> seconds; the wave scales; (blend,
    /// fresnel power, perturbation, reflection); the glitter's three; one over the extinction depths;
    /// the depth fade's start and one over its length; the sun's direction and colour, straight up and
    /// black without one.
    /// </summary>
    internal static void Fable3Constants(
        ReadOnlySpan<float> theme, ref Vector4 phases, float dt, bool sun, Vector3 sunColour, Vector3 sunDirection,
        Span<Vector4> rows)
    {
        // A direction is a turn: 0 is +y, a quarter +x.
        (float x0, float y0) = MathF.SinCos(theme[Engine_ClassicThemeFable3.WaterWavesDirection1 / 4] * MathF.Tau);
        (float x1, float y1) = MathF.SinCos(theme[Engine_ClassicThemeFable3.WaterWavesDirection2 / 4] * MathF.Tau);
        float scale0 = theme[Engine_ClassicThemeFable3.WaterWavesScale1 / 4];
        float scale1 = theme[Engine_ClassicThemeFable3.WaterWavesScale2 / 4];
        float step0 = theme[Engine_ClassicThemeFable3.WaterWavesSpeed1 / 4] * dt * scale0;
        float step1 = theme[Engine_ClassicThemeFable3.WaterWavesSpeed2 / 4] * dt * scale1;
        phases += new Vector4(x0 * step0, y0 * step0, x1 * step1, y1 * step1);
        float fadeStart = theme[Engine_ClassicThemeFable3.WaterDepthFadeStart / 4];

        rows[0] = phases;
        rows[1] = new Vector4(scale0, scale1, 0f, 0f);
        rows[2] = new Vector4(
            theme[Engine_ClassicThemeFable3.WaterWavesBlend / 4], theme[Engine_ClassicThemeFable3.WaterFresnelPower / 4],
            theme[Engine_ClassicThemeFable3.WaterPerturbation / 4], theme[Engine_ClassicThemeFable3.WaterReflection / 4]);
        rows[3] = new Vector4(
            theme[Engine_ClassicThemeFable3.WaterGlitterScatter / 4], theme[Engine_ClassicThemeFable3.WaterGlitterStrength / 4],
            theme[Engine_ClassicThemeFable3.WaterGlitterShininess / 4], 0f);
        rows[4] = new Vector4(
            Reciprocal(theme[Engine_ClassicThemeFable3.WaterExtinctionRed / 4]),
            Reciprocal(theme[Engine_ClassicThemeFable3.WaterExtinctionGreen / 4]),
            Reciprocal(theme[Engine_ClassicThemeFable3.WaterExtinctionBlue / 4]), 0f);
        rows[5] = new Vector4(
            fadeStart, Reciprocal(theme[Engine_ClassicThemeFable3.WaterDepthFadeEnd / 4] - fadeStart), 0f, 0f);
        rows[6] = sun ? new Vector4(sunDirection.X, sunDirection.Y, sunDirection.Z, 0f) : new Vector4(0f, 0f, 1f, 0f);
        rows[7] = sun ? new Vector4(sunColour.X, sunColour.Y, sunColour.Z, 1f) : Vector4.Zero;
    }

    /// <summary>One over a depth. The title divides as it is; a zero depth stays finite here, because a register that is infinite makes the stage's product with a zero distance undefined.</summary>
    private static float Reciprocal(float depth) =>
        MathF.Abs(depth) > 1e-6f ? 1f / depth : MathF.CopySign(1e6f, depth);

    private static void PumpFable3(float dt, bool sun, Vector3 colour, Vector3 direction)
    {
        Fable3Constants(Engine_ClassicThemeFable3.Block, ref _wavePhases, dt, sun, colour, direction, _fable3Rows);
        for (int i = 0; i < Fable3Rows; i++)
        {
            _fable3Floats[i * 4] = _fable3Rows[i].X;
            _fable3Floats[i * 4 + 1] = _fable3Rows[i].Y;
            _fable3Floats[i * 4 + 2] = _fable3Rows[i].Z;
            _fable3Floats[i * 4 + 3] = _fable3Rows[i].W;
        }
        Engine_ClassicConstants.SetFrame(true, Engine_ClassicRegisters.Ps.WaterConstantParams, _fable3Floats);
    }

    /// <summary>
    /// The ocean's height: the bodies', the theme's offset (`sub_82251C30`, 0x82251FB0), and below it
    /// by a thirtieth of the eye's distance to it, 0.1 to 3 m (`sub_821A9EB0`, 0x821A9F78..0x821AA008),
    /// so that the patches it runs under win. One eye's on split screen: the first view's.
    /// </summary>
    private static void PlaceOceanFable3(Surface surface)
    {
        if (!surface.Vista)
        {
            return;
        }
        float? eye = Engine_ClassicViews.Camera(0) is { } camera ? camera.GlobalPosition.Y : null;
        float height = Fable3OceanHeight(
            surface.BaseHeight, Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.OceanWaterHeightOffset), eye);
        if (height != surface.Height)
        {
            surface.Height = height;
            surface.Core.SetShaderParameter(WaterHeightName, new Vector4(height, height, height, height));
        }
    }

    internal static float Fable3OceanHeight(float bodies, float offset, float? eye) =>
        bodies - 0.1f + Engine_LevelScene.ComputeVistaOceanLocalY(bodies, offset, eye);

    /// <summary>A body's patches: the plain material, its misted twin beside it.</summary>
    private static ShaderMaterial? BuildFable3(
        WaterBody body, TerrainMesh mesh, Engine_WaterMaterial.ReadAsset read,
        Engine_WaterMaterial.FindByName? findByName, out string error)
    {
        error = string.Empty;
        ShaderMaterial? plain = PatchFable3(Fable3PatchEntry);
        if (plain is null)
        {
            error = "the water pair did not compose";
            return null;
        }
        ShaderMaterial? misted = Engine_ClassicShaders.HasEntry(Fable3MistedEntry) ? PatchFable3(Fable3MistedEntry) : null;
        if (misted is not null)
        {
            plain.SetMeta(MistedPairMeta, misted);
            misted.SetMeta(MistedPairMeta, plain);
            misted.SetShaderParameter("ps_g_MistHeightSampler", Engine_ClassicMist.FlatHeight);
        }
        Texture2D mask = MaskInto(body, mesh);
        Texture2D? normal = Engine_WaterMaterial.LoadTexture(body.NormalMapPath, read, findByName);
        foreach (ShaderMaterial? material in new[] { plain, misted })
        {
            if (material is null)
            {
                continue;
            }
            material.SetShaderParameter("ps_g_WaterMaskSampler", mask);
            if (normal is not null)
            {
                material.SetShaderParameter(NormalSamplerName, normal);
            }
        }
        // Published last: the builder is a worker and the main thread's Pump writes from here on.
        lock (_surfaces)
        {
            _surfaces.Add(new Surface { Core = plain, MistedCore = misted });
        }
        return plain;
    }

    private static ShaderMaterial? PatchFable3(string pixelEntry)
    {
        Shader? shader = Engine_ClassicShaders.Compose(Fable3VertexEntry, pixelEntry, Fable3RenderMode, 0, Fable3Defines);
        return shader is null ? null : SurfaceMaterial(shader, -2);
    }

    /// <summary>A water material: the haze's tables bound, one of ours to the mirror and the driver.</summary>
    private static ShaderMaterial SurfaceMaterial(Shader shader, int priority)
    {
        var material = new ShaderMaterial { Shader = shader, RenderPriority = priority };
        material.SetMeta(Meta, true);
        material.SetMeta(Engine_ClassicMaterial.ClassicMeta, true);
        material.SetShaderParameter("ps_g_Extinction", Engine_ClassicAtmosphere.ExtinctionTexture);
        material.SetShaderParameter("ps_g_InScattering", Engine_ClassicAtmosphere.InScatteringTexture);
        return material;
    }

    /// <summary>
    /// The ocean: one quad whose corners {0, 1} the vertex stage carries to the eye's x and y plus
    /// and minus 2850 m at g_WaterHeight. Drawn behind the patches, as the title does.
    /// </summary>
    private static MeshInstance3D? BuildOceanFable3(float height, Texture2D? normal, out string error)
    {
        error = string.Empty;
        Shader? shader = Engine_ClassicShaders.Compose(
            Fable3OceanVertexEntry, Fable3OceanEntry, Fable3RenderMode, 0, Fable3Defines);
        if (shader is null)
        {
            error = "the ocean pair did not compose";
            return null;
        }
        ShaderMaterial material = SurfaceMaterial(shader, -1);
        if (normal is not null)
        {
            material.SetShaderParameter(NormalSamplerName, normal);
        }
        // The stage reads the guest's x and y of the vertex, which are -x and z here.
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new[]
        {
            new Vector3(0f, 0f, 0f), new Vector3(-1f, 0f, 0f), new Vector3(0f, 0f, 1f), new Vector3(-1f, 0f, 1f),
        };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2, 2, 1, 3 };
        var mesh = new ArrayMesh();
        Refii.Core.Engine_ArrayMeshes.AddSurface(mesh, Mesh.PrimitiveType.Triangles, arrays);
        mesh.CustomAabb = new Aabb(new Vector3(-8192f, -8192f, -8192f), new Vector3(16384f, 16384f, 16384f));
        var surface = new Surface { Core = material, Vista = true, BaseHeight = height };
        // Its height without an eye; the main thread's Pump, which may ask for the camera, places it.
        float unseen = Fable3OceanHeight(height, 0f, null);
        material.SetShaderParameter(WaterHeightName, new Vector4(unseen, unseen, unseen, unseen));
        var node = new MeshInstance3D
        {
            Mesh = mesh,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            TopLevel = true,
            ExtraCullMargin = 16384f,
        };
        surface.Node = node;
        surface.Attached = true;
        lock (_surfaces)
        {
            _surfaces.Add(surface);
        }
        return node;
    }
}
