namespace Refii.Tests;

using System;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using Refii.Level;

/// <summary>Fable 3's ground: which quadrants the splat layers keep and which the baked page takes.</summary>
[TestSuite]
[RequireGodotRuntime]
public class ClassicGroundFadeTests
{
    private static readonly Vector3 Min = new(100f, 200f, 4f);
    private static readonly Vector3 Max = new(116f, 216f, 6f);

    [TestCase]
    public void AFadeOfNothingAtFortyEightMetresIsWholeAtSixtyFour()
    {
        Vector4 fade = Engine_ClassicGroundFade.FadeConstant;
        AssertThat(Mathf.Abs((48f * 48f * fade.X) + fade.Y)).IsLess(1e-5f);
        AssertThat(Mathf.Abs((64f * 64f * fade.X) + fade.Y - 1f)).IsLess(1e-5f);
        // The two words the title holds at 0x832A4A88.
        AssertThat(BitConverter.SingleToUInt32Bits(fade.X)).IsEqual(0x3A124925u);
        AssertThat(BitConverter.SingleToUInt32Bits(fade.Y)).IsEqual(0xBFA49249u);
    }

    [TestCase]
    public void APatchChangesSideByItsFarthestAndItsNearestPoint()
    {
        // Level with the patch's middle and beside its low edge: the farthest corner is x + 16.
        Engine_ClassicGroundFade.Side At(float away) =>
            Engine_ClassicGroundFade.SideOf(Min, Max, new Vector3(Min.X - away, 208f, 5f));
        float corner = Mathf.Sqrt((48f * 48f) - (8f * 8f) - 1f) - 16f;
        AssertThat(At(corner - 0.01f)).IsEqual(Engine_ClassicGroundFade.Side.Layers);
        AssertThat(At(corner + 0.01f)).IsEqual(Engine_ClassicGroundFade.Side.Both);
        AssertThat(At(63.99f)).IsEqual(Engine_ClassicGroundFade.Side.Both);
        AssertThat(At(64.01f)).IsEqual(Engine_ClassicGroundFade.Side.Page);
        AssertThat(Engine_ClassicGroundFade.SideOf(Min, Max, new Vector3(108f, 208f, 5f))).IsEqual(Engine_ClassicGroundFade.Side.Layers);
    }

    [TestCase]
    public void TheMarginOnlyWidensTheMiddle()
    {
        for (float away = 0f; away < 100f; away += 0.5f)
        {
            var eye = new Vector3(Min.X - away, 230f, 20f);
            Engine_ClassicGroundFade.Side exact = Engine_ClassicGroundFade.SideOf(Min, Max, eye);
            Engine_ClassicGroundFade.Side wide = Engine_ClassicGroundFade.SideOf(Min, Max, eye, 4f);
            AssertThat(wide == exact || wide == Engine_ClassicGroundFade.Side.Both).IsTrue();
        }
        AssertThat(Engine_ClassicGroundFade.Join(Engine_ClassicGroundFade.Side.Page, Engine_ClassicGroundFade.Side.Page))
            .IsEqual(Engine_ClassicGroundFade.Side.Page);
        AssertThat(Engine_ClassicGroundFade.Join(Engine_ClassicGroundFade.Side.Page, Engine_ClassicGroundFade.Side.Layers))
            .IsEqual(Engine_ClassicGroundFade.Side.Both);
    }

    [TestCase]
    public void ThePageStageIsTheBlendingOne()
    {
        AssertThat(Engine_ClassicGroundFade.PageEntry(false, false)).IsEqual("PSHADER_LANDSCAPE_BACKGROUND_BLENDING_RENDER");
        AssertThat(Engine_ClassicGroundFade.PageEntry(false, true)).IsEqual("PSHADER_LANDSCAPE_BACKGROUND_BLENDING_LIGHTMAPPED_RENDER");
        AssertThat(Engine_ClassicGroundFade.PageEntry(true, false)).IsEqual("PSHADER_LANDSCAPE_BACKGROUND_MIST_BLENDING_RENDER");
        AssertThat(Engine_ClassicGroundFade.PageEntry(true, true)).IsEqual("PSHADER_LANDSCAPE_BACKGROUND_MIST_BLENDING_LIGHTMAPPED_RENDER");
    }

    [TestCase]
    public void ALayersOwnGateStaysBehindTheDistanceTest()
    {
        const string own = "#define FIRST\n#define XR_POSITION_OUT(p) (p); xr_killed = 0.0; if (gone) { POSITION = far; }\n#define LAST";
        string defines = Engine_ClassicGroundFade.LayerDefines(own, Engine_ClassicGroundFade.Draw.Base);
        AssertThat(defines).Contains("uniform vec4 xr_patch_min");
        AssertThat(defines).Contains("if (!(!xr_paged)) { POSITION = vec4(2.0, 2.0, 2.0, 1.0); } } xr_killed = 0.0; if (gone)");
        AssertThat(defines).Contains("\n#define LAST");
        AssertThat(Engine_ClassicGroundFade.LayerDefines(own, Engine_ClassicGroundFade.Draw.BaseOverPage)).Contains("if (!(xr_paged && !xr_gone))");
        AssertThat(Engine_ClassicGroundFade.PageDefines).Contains("if (!(xr_paged))");
    }

    [TestCase]
    public void APatchFindsThePageUnderAllItsQuadrants()
    {
        // Four tiles by two of eight metres: two pages of two tiles by two, side by side.
        var body = new EhfParsedBody();
        const int width = 4 * 17, height = 2;
        var u = new byte[width * height * 2];
        var v = new byte[width * height * 2];
        for (int row = 0; row < height; row++)
        {
            for (int at = 0; at < width; at++)
            {
                int texel = (row * width) + at;
                u[texel * 2] = (byte)at;
                v[texel * 2] = (byte)(100 + (row * 40) + (at % 17));
            }
        }
        body.WeightMasks.Add(new EhfPaintResource { Width = width, Height = height, Data = u });
        body.WeightMasks.Add(new EhfPaintResource { Width = width, Height = height, Data = v });
        for (int p = 0; p < 2; p++)
        {
            var patch = new EhfBackgroundPatch();
            patch.AabbMin[0] = p * 16f;
            patch.AabbMax[0] = (p + 1) * 16f;
            patch.AabbMax[1] = 16f;
            patch.Pages.Add((0u, 0u));
            body.BackgroundPatches.Add(patch);
        }
        var heights = new GhfHeights { Width = 65, Height = 33, Values = new float[65 * 33], Spacing = 0.5f };
        Engine_ClassicGroundFade.Pages pages = Engine_ClassicGroundFade.Pages.For(Array.Empty<byte>(), body, heights)!;

        AssertThat(string.Join(",", pages.Find(0f, 0f, 16f, out _)!)).IsEqual("0,0,0,0");
        AssertThat(string.Join(",", pages.Find(16f, 0f, 16f, out Vector2[]? uvs)!)).IsEqual("1,1,1,1");
        AssertThat(uvs!.Length).IsEqual(4 * 17 * 17);
        // Quadrant 3 (the high half of both axes), vertex (i 5, j 2): U by column, V by row.
        Vector2 at3 = uvs[(3 * 17 * 17) + (2 * 17) + 5];
        AssertThat(Mathf.Abs(at3.X - ((((3 * 17) + 5) * 256) / 65535f))).IsLess(1e-6f);
        AssertThat(Mathf.Abs(at3.Y - ((142 * 256) / 65535f))).IsLess(1e-6f);

        // Across the two pages: each quadrant its own. Off the maps, or of another size: none.
        AssertThat(string.Join(",", pages.Find(8f, 0f, 16f, out _)!)).IsEqual("0,1,0,1");
        AssertThat(pages.Find(32f, 0f, 16f, out _) is null).IsTrue();
        AssertThat(pages.Find(24f, 0f, 16f, out _) is null).IsTrue();
        AssertThat(pages.Find(0f, 0f, 32f, out _) is null).IsTrue();
        AssertThat(Engine_ClassicGroundFade.Pages.For(Array.Empty<byte>(), new EhfParsedBody(), heights)).IsNull();
    }
}
