namespace Refii.Tests;

using System;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using Refii.Core;
using Refii.Models;

/// <summary>The constants Fable 3's particles, trails and decals read of their own draw under Classic Godot.</summary>
[TestSuite]
public class ClassicEffectsFable3Tests
{
    private static void Fable3(Action test)
    {
        Engine_Title was = Engine_Title.Active;
        Engine_Title.Active = Engine_Title.Fable3;
        try { test(); }
        finally { Engine_Title.Active = was; Engine_ClassicShaders.Clear(); }
    }

    private static (string Vertex, string Pixel) Adapt(string vertexEntry, string pixelEntry, string vertex, string pixel)
    {
        Engine_ClassicEffectsFable3.AdaptStages(vertexEntry, pixelEntry, ref vertex, ref pixel);
        return (vertex, pixel);
    }

    private static string Vs(int register) => $"XR_VS_CONST({register}, xr_const(xr_vs_constants, {register}))";

    [TestCase]
    public void AParticleIsColouredByItsGroupAndNotByAnEmptyRegister() => Fable3(() =>
    {
        foreach (string entry in new[] { "FACE_ME_VERTEX_SHADER", "TRAILS_VERTEX_SHADER", "DOUBLE_TRAILS_VERTEX_SHADER" })
        {
            (string vertex, _) = Adapt(entry, "", $"a = {Vs(115)}.w; b = {Vs(96)}.x; c = {Vs(100)}.x;", "");
            AssertThat(vertex).IsEqual("uniform vec4 xr_effect_colour = vec4(1.0);\nuniform vec4 xr_effect_scattering = vec4(0.0);\n" +
                $"a = xr_effect_colour.w; b = xr_effect_scattering.x; c = {Vs(100)}.x;");
        }
    });

    [TestCase]
    public void TheDisplacementStageTakesTheFramesCamera() => Fable3(() =>
    {
        (string vertex, _) = Adapt("FACE_ME_DISPLACEMENT_VERTEX_SHADER", "", $"{Vs(115)} {Vs(99)} {Vs(8)} {Vs(114)} {Vs(28)}", "");
        AssertThat(vertex).IsEqual($"uniform vec4 xr_effect_colour = vec4(1.0);\n{Vs(100)} {Vs(101)} {Vs(43)} xr_effect_colour {Vs(28)}");
    });

    [TestCase]
    public void EachParticleStageReadsItsHazeAndOpacityFromItsOwnRegisters() => Fable3(() =>
    {
        const string read = "xr_const(xr_ps_constants, 79) xr_const(xr_ps_constants, 78) xr_const(xr_ps_constants, 69) xr_const(xr_ps_constants, 20)";
        (_, string plain) = Adapt("FACE_ME_VERTEX_SHADER", "PSHADER_PARTICLEMATERIAL_ANIM0_BLEND0_DEPTH1_ATLASED0", "", read);
        AssertThat(plain).EndsWith("\nxr_effect_opacity xr_effect_haze_extinction xr_const(xr_ps_constants, 69) xr_const(xr_ps_constants, 20)");
        (_, string moving) = Adapt("FACE_ME_VERTEX_SHADER", "PSHADER_PARTICLEMATERIAL_ANIM1_BLEND0_DEPTH0_ATLASED0", "", read);
        AssertThat(moving).EndsWith("\nxr_effect_haze_extinction xr_effect_haze_colour xr_effect_opacity xr_const(xr_ps_constants, 20)");
        AssertThat(moving).Contains("uniform vec4 xr_effect_opacity = vec4(0.0, 0.0, 0.0, 1.0);");
    });

    [TestCase]
    public void ADecalHasAnOpacityAndAFade() => Fable3(() =>
    {
        (string vertex, string pixel) = Adapt("VSHADER_DECAL", "PSHADER_DECAL",
            "xr_const(xr_vs_constants, 8).w xr_const(xr_vs_constants, 60).w", "xr_const(xr_ps_constants, 48).x xr_const(xr_ps_constants, 20).www");
        AssertThat(vertex).IsEqual("uniform vec4 xr_decal_light_alpha = vec4(0.0, 0.0, 0.0, 1.0);\nxr_decal_light_alpha.w xr_const(xr_vs_constants, 60).w");
        AssertThat(pixel).IsEqual("uniform vec4 xr_decal_distance_alpha = vec4(1.0);\nxr_decal_distance_alpha.x xr_const(xr_ps_constants, 20).www");
    });

    [TestCase]
    public void OtherStagesAndFable2AreLeftAlone()
    {
        const string vertex = "xr_const(xr_vs_constants, 115)", pixel = "xr_const(xr_ps_constants, 78)";
        AssertThat(Adapt("FACE_ME_VERTEX_SHADER", "PSHADER_PARTICLEMATERIAL_ANIM0_BLEND0_DEPTH0_ATLASED0", vertex, pixel)).IsEqual((vertex, pixel));
        Fable3(() => AssertThat(Adapt("VSHADER_LANDSCAPEMATERIAL_AMB3", "PSHADER_LANDSCAPEMATERIAL", vertex, pixel)).IsEqual((vertex, pixel)));
    }

    /// <summary>ONE and ZERO count the colour's brightness; every other source blend the alpha.</summary>
    [TestCase]
    public void AnAddedGroupIsAsOpaqueAsItIsBright()
    {
        AssertThat(Engine_ClassicEffectsFable3.OpacityOf(1).W).IsEqual(0f);
        Vector4 bright = Engine_ClassicEffectsFable3.OpacityOf(2);
        AssertThat(bright.X + bright.Y + bright.Z).IsEqualApprox(1f, 1e-4f);
        AssertThat(Engine_ClassicEffectsFable3.OpacityOf(6)).IsEqual(new Vector4(0f, 0f, 0f, 1f));
    }

    [TestCase]
    public void ADecalOutsideEveryCellGetsNoProbeLight()
    {
        AssertThat(Engine_ClassicEffectsFable3.DecalProbeLight(default)).IsEqual(Vector3.Zero);
        var even = new Vector3[9];
        even[0] = new Vector3(1f, 2f, 3f);
        AssertThat(Engine_ClassicEffectsFable3.DecalProbeLight(even).Z).IsEqualApprox(3f * 0.22093952f, 1e-5f);
    }
}
