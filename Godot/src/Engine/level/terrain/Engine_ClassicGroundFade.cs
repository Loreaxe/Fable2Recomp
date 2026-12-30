using System.Collections.Generic;
using Godot;
using Refii.Models;

namespace Refii.Level;

/// <summary>
/// Fable 3's hand-over from a landscape patch's splat layers to its baked colour page, 48 to 64 m
/// from the eye, for the classic renderer.
/// </summary>
/// <remarks>
/// THE TITLE'S RULE (`sub_821FCC40`, disc): a patch whose farthest corner is nearer than 48 m
/// (2304 squared) is all foreground, and one whose nearest point is past 64 m (4096) all
/// background. Between them each 16-cell quadrant is tested on its own, by its farthest corner
/// against 48 m, with the patch's own height range. A quadrant past 48 m is drawn twice:
/// - the background tile under it, opaque, on `PSHADER_LANDSCAPE_BACKGROUND_[MIST_]BLENDING_*`
///   (`sub_821FF540` asks `sub_821FCF68` for the same tiles), its colour scaled by the fade;
/// - every splat layer over it, its base layer included, with destination ONE and the 1/255
///   threshold (`sub_8220A3D0` 0x8220AD14..0x8220AD3C), its weight scaled by one minus the fade.
/// The fade is saturate(d2 * x + y), g_BackgroundFadeDistanceSquaredFactorAndOffset (c48) =
/// (1/1792, -9/7) from 0x832A4A88: 0 at 48 m and 1 at 64 m, so the two shares always sum to one.
///
/// THE TWO DRAWS HERE. The page is a node of its own beside the patch, over the patch's mesh and
/// its own vertex stage, so the layers add over exactly the depth the page wrote. The quadrant
/// test runs in the vertex stage, from the eye register the fade itself reads, which makes it
/// right in both halves of a split screen. A patch wholly on one side shows only that side's node.
/// </remarks>
public static class Engine_ClassicGroundFade
{
    /// <summary>48 m squared: the farthest corner from which a quadrant takes the page.</summary>
    public const float StartSquared = 2304f;

    /// <summary>64 m squared: the nearest point past which the splat layers are gone.</summary>
    public const float EndSquared = 4096f;

    /// <summary>g_BackgroundFadeDistanceSquaredFactorAndOffset, both stages' (0x832A4A88).</summary>
    public static readonly Vector4 FadeConstant =
        new(1f / (EndSquared - StartSquared), -StartSquared / (EndSquared - StartSquared), 0f, 0f);

    /// <summary>On a patch's mesh: the materials of the pages under it, made with the patch.</summary>
    public static readonly StringName PageMeta = "classic_ground_page";

    /// <summary>On a page's material: (origin x, origin y, metres per cell) of its landscape, guest axes.</summary>
    public static readonly StringName GridMeta = "classic_ground_grid";

    /// <summary>The metres a node's switch keeps clear of the shader's own test, for a camera that moves.</summary>
    private const float Margin = 4f;

    /// <summary>Which of a quadrant's draws a composition keeps.</summary>
    public enum Draw
    {
        /// <summary>The base layer as the ground itself: the quadrants short of 48 m.</summary>
        Base,

        /// <summary>The base layer added over the page: the quadrants past it, to 64 m.</summary>
        BaseOverPage,

        /// <summary>A layer that is additive at any distance, to 64 m.</summary>
        Layer,

        /// <summary>The page: the quadrants past 48 m.</summary>
        Page,
    }

    /// <summary>The patch's corners for the vertex stage's test, guest axes.</summary>
    private const string Bounds = "uniform vec4 xr_patch_min = vec4(0.0);\nuniform vec4 xr_patch_max = vec4(0.0);\n";

    /// <summary>
    /// A vertex-stage statement, for a composition's XR_POSITION_OUT, that moves the quadrants
    /// <paramref name="draw"/> does not take outside the clip volume. CUSTOM0.x is the quadrant and
    /// c19 of the pixel file the eye.
    /// </summary>
    private static string Gate(Draw draw) =>
        "{ vec3 xr_eye = xr_const(xr_ps_constants, 19).xyz; " +
        "vec2 xr_half = (xr_patch_max.xy - xr_patch_min.xy) * 0.5; " +
        "vec3 xr_lo = vec3(xr_patch_min.xy + xr_half * vec2(float(uint(CUSTOM0.x) & 1u), float(uint(CUSTOM0.x) >> 1u)), xr_patch_min.z); " +
        "vec3 xr_hi = vec3(xr_lo.xy + xr_half, xr_patch_max.z); " +
        "vec3 xr_farthest = max(abs(xr_eye - xr_lo), abs(xr_eye - xr_hi)); " +
        "vec3 xr_nearest = max(max(xr_lo - xr_eye, xr_eye - xr_hi), vec3(0.0)); " +
        "bool xr_paged = dot(xr_farthest, xr_farthest) >= 2304.0; " +
        "bool xr_gone = dot(xr_nearest, xr_nearest) > 4096.0; " +
        $"if (!({Keep(draw)})) {{ POSITION = vec4(2.0, 2.0, 2.0, 1.0); }} }} ";

    private static string Keep(Draw draw) => draw switch
    {
        Draw.Base => "!xr_paged",
        Draw.BaseOverPage => "xr_paged && !xr_gone",
        Draw.Layer => "!xr_gone",
        _ => "xr_paged",
    };

    /// <summary>
    /// <paramref name="quadrantGate"/>, a splat layer's own defines, with this file's test behind
    /// its position statement.
    /// </summary>
    public static string LayerDefines(string quadrantGate, Draw draw)
    {
        const string position = "#define XR_POSITION_OUT(p) (p); ";
        return Bounds + quadrantGate.Replace(position, position + Gate(draw), System.StringComparison.Ordinal);
    }

    /// <summary>
    /// The page's defines over the LANDSCAPEMATERIAL vertex stage: that stage's position is kept to
    /// the bit, and its outputs (TEXCOORD1 the normal, TEXCOORD2 the position) are handed on the way
    /// the background pixel stages take them, as classic_background_vertex.gdshaderinc does.
    /// </summary>
    public static readonly string PageDefines =
        "uniform vec4 xr_background_lightmap = vec4(0.0);\nuniform uint xr_quadrant_mask = 15u;\n" + Bounds +
        "#define XR_POSITION_OUT(p) (p); " + Gate(Draw.Page) +
        "if (((xr_quadrant_mask >> uint(CUSTOM0.x)) & 1u) == 0u) { POSITION = vec4(2.0, 2.0, 2.0, 1.0); } " +
        "{ vec3 xr_up = v_texcoord1.xyz; vec3 xr_at = v_texcoord2.xyz; " +
        "v_texcoord0 = vec4(UV, (xr_at.xy - xr_background_lightmap.xy) * xr_background_lightmap.zw); " +
        "v_texcoord1 = vec4(xr_at, 1.0); v_texcoord2 = vec4(xr_up, 0.0); }\n";

    /// <summary>The pixel stage of a patch's page (`sub_821FF540`'s index: 4 mist + 2 lightmap + blending).</summary>
    public static string PageEntry(bool mist, bool lightmapped) =>
        "PSHADER_LANDSCAPE_BACKGROUND_" + (mist ? "MIST_" : string.Empty) + "BLENDING_" +
        (lightmapped ? "LIGHTMAPPED_" : string.Empty) + "RENDER";

    /// <summary>A landscape file's baked pages, by the 16-cell quadrants of its patches.</summary>
    public sealed class Pages
    {
        private const int Cells = 16;
        private const int Edge = Cells + 1;

        private readonly byte[] _ehf;
        private readonly EhfParsedBody _body;
        private readonly byte[] _u;
        private readonly byte[] _v;
        private readonly int _width;
        private readonly int _height;
        private readonly Vector3 _grid;
        private readonly Dictionary<int, Texture2D?> _textures = new();

        private Pages(byte[] ehf, EhfParsedBody body, byte[] u, byte[] v, int width, int height, Vector3 grid)
        {
            _ehf = ehf;
            _body = body;
            _u = u;
            _v = v;
            _width = width;
            _height = height;
            _grid = grid;
        }

        /// <summary>The file's pages, or null when it has none or no maps of their coordinates (Engine_EhfPages).</summary>
        public static Pages? For(byte[] ehf, EhfParsedBody body, GhfHeights heights)
        {
            if (body.BackgroundPatches.Count == 0 || body.WeightMasks.Count < 2 ||
                body.WeightMasks[0] is not { Data.Length: > 0 } u || body.WeightMasks[1] is not { Data.Length: > 0 } v ||
                u.Width != v.Width || u.Height != v.Height || u.Width % Edge != 0 ||
                u.Data.Length < 2L * u.Width * u.Height || v.Data.Length < 2L * v.Width * v.Height)
            {
                return null;
            }
            return new Pages(ehf, body, u.Data, v.Data, (int)u.Width, (int)u.Height,
                new Vector3(heights.OriginX, heights.OriginZ, heights.Spacing));
        }

        /// <summary>
        /// The background patch under each quadrant of the foreground patch at (<paramref name="x"/>,
        /// <paramref name="y"/>) (the two grids need not start on the same tile), and each vertex's place
        /// on its page in the patch mesh's own order; null when a quadrant has none.
        /// </summary>
        public int[]? Find(float x, float y, float size, out Vector2[]? uvs)
        {
            uvs = null;
            float tile = Cells * _grid.Z;
            int cx = Mathf.RoundToInt((x - _grid.X) / tile), cy = Mathf.RoundToInt((y - _grid.Y) / tile);
            if (Mathf.Abs(size - (2f * tile)) > 0.01f || Mathf.Abs(_grid.X + (cx * tile) - x) > 0.01f ||
                Mathf.Abs(_grid.Y + (cy * tile) - y) > 0.01f || cx < 0 || cy < 0 ||
                (cx + 2) * Edge > _width || cy + 2 > _height)
            {
                return null;
            }
            var found = new[] { -1, -1, -1, -1 };
            for (int q = 0; q < 4; q++)
            {
                float left = x + ((q & 1) * tile), top = y + ((q >> 1) * tile);
                for (int p = 0; p < _body.BackgroundPatches.Count && found[q] < 0; p++)
                {
                    EhfBackgroundPatch patch = _body.BackgroundPatches[p];
                    if (patch.Pages.Count != 0 && left >= patch.AabbMin[0] - 0.01f && top >= patch.AabbMin[1] - 0.01f &&
                        left + tile <= patch.AabbMax[0] + 0.01f && top + tile <= patch.AabbMax[1] + 0.01f)
                    {
                        found[q] = p;
                    }
                }
                if (found[q] < 0)
                {
                    return null;
                }
            }
            uvs = new Vector2[4 * Edge * Edge];
            int k = 0;
            for (int q = 0; q < 4; q++)
            {
                // One row of the maps a tile row: seventeen columns of U and seventeen rows of V
                // side by side (Engine_EhfPages).
                int first = ((cy + (q >> 1)) * _width) + ((cx + (q & 1)) * Edge);
                for (int j = 0; j < Edge; j++)
                {
                    for (int i = 0; i < Edge; i++)
                    {
                        uvs[k++] = new Vector2(Unorm(_u, first + i), Unorm(_v, first + j));
                    }
                }
            }
            return found;
        }

        /// <summary>
        /// A material for each page under one patch (<see cref="Find"/>'s answer), its quadrants set, for
        /// the caller to place; null when a page does not decode.
        /// </summary>
        public Godot.Collections.Array<ShaderMaterial>? Materials(int[] quadrants, string vertexEntry)
        {
            var materials = new Godot.Collections.Array<ShaderMaterial>();
            uint done = 0;
            for (int q = 0; q < 4; q++)
            {
                if ((done & (1u << q)) != 0)
                {
                    continue;
                }
                int patch = quadrants[q];
                if (!_textures.TryGetValue(patch, out Texture2D? texture))
                {
                    texture = Engine_EhfPages.TitlePage(_ehf, _body.BackgroundPatches[patch]);
                    _textures[patch] = texture;
                }
                if (texture is null || Engine_ClassicVista.GroundPage(texture, vertexEntry) is not { } material)
                {
                    return null;
                }
                uint mask = 0;
                for (int other = q; other < 4; other++)
                {
                    mask |= quadrants[other] == patch ? 1u << other : 0u;
                }
                done |= mask;
                material.SetShaderParameter("xr_quadrant_mask", mask);
                material.SetMeta(GridMeta, _grid);
                materials.Add(material);
            }
            return materials;
        }

        private static float Unorm(byte[] map, int texel) => ((map[texel * 2] << 8) | map[(texel * 2) + 1]) / 65535f;
    }

    /// <summary>What a patch shows from where the eyes stand.</summary>
    public enum Side
    {
        /// <summary>All of it short of 48 m from every eye.</summary>
        Layers,

        /// <summary>Some of both.</summary>
        Both,

        /// <summary>All of it past 64 m from every eye.</summary>
        Page,
    }

    /// <summary>
    /// The side of the patch from <paramref name="min"/> to <paramref name="max"/> for one eye,
    /// <paramref name="margin"/> metres inside the title's two distances.
    /// </summary>
    public static Side SideOf(Vector3 min, Vector3 max, Vector3 eye, float margin = 0f)
    {
        Vector3 farthest = (eye - min).Abs().Max((eye - max).Abs());
        Vector3 nearest = (min - eye).Max(eye - max).Max(Vector3.Zero);
        float start = Mathf.Sqrt(StartSquared) - margin, end = Mathf.Sqrt(EndSquared) + margin;
        return farthest.LengthSquared() < start * start ? Side.Layers
            : nearest.LengthSquared() > end * end ? Side.Page
            : Side.Both;
    }

    /// <summary>The side two eyes share, else both.</summary>
    public static Side Join(Side one, Side other) => one == other ? one : Side.Both;

    private sealed class Entry
    {
        public MeshInstance3D Patch = null!;
        public MeshInstance3D[] Pages = null!;
        public Vector3 Min;
        public Vector3 Max;
        public Side Shown = Side.Both;
    }

    private static readonly List<Entry> _entries = new();

    /// <summary>
    /// Puts a patch's pages beside it, a node for each. They follow the patch's layers and shadows;
    /// none when the patch was built without them (it then keeps its splat layers to its end).
    /// </summary>
    public static MeshInstance3D[] Attach(MeshInstance3D patch)
    {
        Godot.Collections.Array<ShaderMaterial> materials = PagesOf(patch);
        if (materials.Count == 0 || patch.GetParent() is not { } parent)
        {
            return System.Array.Empty<MeshInstance3D>();
        }
        var pages = new MeshInstance3D[materials.Count];
        for (int i = 0; i < pages.Length; i++)
        {
            var page = new MeshInstance3D
            {
                Name = $"{patch.Name}_page{i}",
                Mesh = patch.Mesh,
                Layers = patch.Layers,
                CastShadow = patch.CastShadow,
            };
            page.SetSurfaceOverrideMaterial(0, materials[i]);
            parent.AddChild(page);
            page.Owner = patch.Owner;
            pages[i] = page;
        }
        Vector4 min = materials[0].GetShaderParameter("xr_patch_min").AsVector4();
        Vector4 max = materials[0].GetShaderParameter("xr_patch_max").AsVector4();
        lock (_entries)
        {
            _entries.Add(new Entry
            {
                Patch = patch,
                Pages = pages,
                Min = new Vector3(min.X, min.Y, min.Z),
                Max = new Vector3(max.X, max.Y, max.Z),
            });
        }
        for (int i = 0; i < pages.Length; i++)
        {
            Engine_ClassicVistaMist.Track(pages[i], materials[i]);
        }
        return pages;
    }

    private static Godot.Collections.Array<ShaderMaterial> PagesOf(MeshInstance3D patch) =>
        patch.Mesh is { } mesh && mesh.HasMeta(PageMeta)
            ? mesh.GetMeta(PageMeta).AsGodotArray<ShaderMaterial>()
            : new Godot.Collections.Array<ShaderMaterial>();

    /// <summary>
    /// The heightfield's bake on a patch's page: the lightmapped stage, with the landscape's origin
    /// and UV factor as a vista's page takes them.
    /// </summary>
    public static void BindBake(MeshInstance3D patch, Texture2D bake, Texture2D? intensity, System.Func<Vector3, (Vector2 Origin, Vector2 Factor)> place)
    {
        Godot.Collections.Array<ShaderMaterial> materials = PagesOf(patch);
        if (materials.Count == 0)
        {
            return;
        }
        (Vector2 origin, Vector2 factor) = place(materials[0].GetMeta(GridMeta).AsVector3());
        var baked = new Godot.Collections.Array<ShaderMaterial>();
        foreach (ShaderMaterial material in materials)
        {
            baked.Add(Engine_ClassicVista.Lightmapped(material, bake, origin, factor, intensity) ?? material);
        }
        patch.Mesh.SetMeta(PageMeta, baked);
    }

    /// <summary>
    /// Main thread, once a frame, after the frame's registers are written: hides the node a patch
    /// does not need. The shaders decide each quadrant; this only saves the empty draws.
    /// </summary>
    public static void Pump()
    {
        lock (_entries)
        {
            if (_entries.Count == 0)
            {
                return;
            }
            Vector3 first = Eye(0);
            bool split = Engine_ClassicConstants.Views == 2;
            Vector3 second = split ? Eye(1) : first;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                Entry entry = _entries[i];
                if (!Valid(entry))
                {
                    _entries.RemoveAt(i);
                    continue;
                }
                Side side = SideOf(entry.Min, entry.Max, first, Margin);
                if (split)
                {
                    side = Join(side, SideOf(entry.Min, entry.Max, second, Margin));
                }
                if (side == entry.Shown)
                {
                    continue;
                }
                entry.Shown = side;
                Show(entry, side);
            }
        }
    }

    private static bool Valid(Entry entry)
    {
        bool valid = GodotObject.IsInstanceValid(entry.Patch);
        foreach (MeshInstance3D page in entry.Pages)
        {
            valid &= GodotObject.IsInstanceValid(page);
        }
        return valid;
    }

    private static void Show(Entry entry, Side side)
    {
        entry.Patch.Visible = side != Side.Page;
        foreach (MeshInstance3D page in entry.Pages)
        {
            page.Visible = side != Side.Layers;
        }
    }

    private static Vector3 Eye(int view)
    {
        System.Span<float> eye = stackalloc float[4];
        Engine_ClassicConstants.ReadFrameView(view, true, Engine_ClassicRegisters.Ps.EyePosition, eye);
        return new Vector3(eye[0], eye[1], eye[2]);
    }

    /// <summary>Drops the tracked patches on region unload, both their nodes shown again.</summary>
    public static void ClearRegionCaches()
    {
        lock (_entries)
        {
            foreach (Entry entry in _entries)
            {
                if (Valid(entry))
                {
                    Show(entry, Side.Both);
                }
            }
            _entries.Clear();
        }
    }
}
