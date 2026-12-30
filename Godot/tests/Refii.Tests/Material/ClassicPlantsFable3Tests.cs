namespace Refii.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using Refii.Core;
using Refii.Level;
using Refii.Lighting;
using Refii.Models;
using T = Refii.Models.Engine_ClassicTokensFable3;

/// <summary>What Fable 3's plants read under Classic Godot: the translucency, the ground's bake, their scene's light.</summary>
[TestSuite]
public class ClassicPlantsFable3Tests
{
    private static void Fable3(Action test)
    {
        Engine_Title was = Engine_Title.Active;
        Engine_Title.Active = Engine_Title.Fable3;
        try { test(); }
        finally { Engine_Title.Active = was; Engine_ClassicShaders.Clear(); }
    }

    [TestCase]
    public void ALeafTakesItsTranslucencyFromTheHostRegisterAndATrunkKeepsItsStage() => Fable3(() =>
    {
        const string read = "a = xr_const(xr_vs_constants, 43).x; b = xr_const(xr_vs_constants, 113).x;";
        AssertThat(Engine_ClassicPlantsFable3.AdaptStage("VSHADER_TREEMATERIAL_LGHTS1_AMB2_SP0_TRUNK0", read, ""))
            .IsEqual("a = xr_const(xr_vs_constants, 202).x; b = xr_const(xr_vs_constants, 113).x;");
        AssertThat(Engine_ClassicPlantsFable3.AdaptStage("VSHADER_TREEMATERIAL_LGHTS1_AMB1_SP0_TRUNK0", read, ""))
            .IsEqual("a = xr_const(xr_vs_constants, 43).x; b = xr_const(xr_vs_constants, 202).x;");
        AssertThat(Engine_ClassicPlantsFable3.AdaptStage("VSHADER_TREEMATERIAL_LGHTS_ANY_AMB2_SP1_TRUNK1", read, "")).IsEqual(read);
        AssertThat(Engine_ClassicPlantsFable3.AdaptStage("VSHADER_PARTICLEMATERIAL", read, "")).IsEqual(read);
    });

    /// <summary>Two to the power of minus infinity is no number on a PC driver: the exponent stays finite.</summary>
    [TestCase]
    public void ACanopysPowerOfZeroIsZeroOnEveryDriver() => Fable3(() =>
    {
        const string read = "vec4 c255 = uintBitsToFloat(uvec4(0x3F800000u, 0x3F000000u, 0x0u, 0xFF800000u));";
        string adapted = Engine_ClassicPlantsFable3.AdaptStage("VSHADER_TREEMATERIAL_LGHTS1_AMB2_SP0_TRUNK0", read, "");
        AssertThat(adapted).IsEqual(read.Replace("0xFF800000u", "0xC9742400u"));
        float exponent = BitConverter.UInt32BitsToSingle(0xC9742400u);
        AssertThat(float.IsFinite(exponent) && MathF.Pow(2f, exponent) == 0f).IsTrue();
    });

    [TestCase]
    public void Fable2KeepsItsStages()
    {
        const string read = "xr_const(xr_vs_constants, 43)";
        AssertThat(Engine_ClassicPlantsFable3.AdaptStage("VSHADER_TREEMATERIAL_LGHTS1_AMB2_SP0_TRUNK0", read, "")).IsEqual(read);
    }

    [TestCase]
    public void ARepeatedStageReadsTheGroundFromTheInstance() => Fable3(() =>
    {
        const string entry = "VSHADER_REPEATEDMATERIAL_COLL0_GRASS1_NRM0_WIND0";
        const string light = "r5.xyz = xr_tfetch2D(vs_s17, r3.zw, vec2(0.5, 0.5)).xyz;";
        const string shade = "r9.yzw = xr_tfetch2D(vs_s16, r12.yx, vec2(0.5, 0.5)).xyz;";
        AssertThat(Engine_ClassicPlantsFable3.AdaptStage(entry, light + shade, Engine_ClassicPlantsFable3.Defines))
            .IsEqual("r5.xyz = XR_GROUND_BAKE(COLOR).rgb;r9.yzw = vec3(1.0, XR_GROUND_BAKE(COLOR).a, 0.0);");
        AssertThat(Engine_ClassicPlantsFable3.AdaptStage(entry, light + shade, "")).IsEqual(light + shade);
        AssertThat(Engine_ClassicPlantsFable3.AdaptStage("VSHADER_LANDSCAPEMATERIAL_AMB3", light, Engine_ClassicPlantsFable3.Defines)).IsEqual(light);
    });

    private static Engine_ClassicGroundBake Bake()
    {
        // 3 x 3 samples two metres apart: four metres of ground under a 2 x 1 page, dark then bright.
        var grid = new GhfHeights { Width = 3, Height = 3, OriginX = 10f, OriginZ = -4f, Spacing = 2f, Values = new float[9] };
        var bake = new Engine_ClassicGroundBake();
        byte[] colour = { 255, 0, 0, 255, 0, 255, 0, 255 };
        byte[] intensity = { 51, 255, 0, 255, 0, 51, 255, 255 };
        AssertThat(bake.Add(grid, (colour, 2, 1), (intensity, 2, 1))).IsTrue();
        return bake;
    }

    [TestCase]
    public void TheBakeIsTheColourTimesTheTwoPartIntensity()
    {
        Engine_ClassicGroundBake bake = Bake();
        AssertThat(bake.TrySample(10.5f, -2f, out Color left)).IsTrue();
        AssertThat(left.R).IsEqualApprox(0.2f, 1e-4f);
        AssertThat(left.G).IsEqualApprox(0f, 1e-4f);
        AssertThat(left.A).IsEqualApprox(1f, 1e-4f);
        AssertThat(bake.TrySample(13.5f, -2f, out Color right)).IsTrue();
        AssertThat(right.G).IsEqualApprox(31f, 1e-3f);
        AssertThat(right.A).IsEqualApprox(0.2f, 1e-4f);
        AssertThat(bake.TrySample(9f, -2f, out _)).IsFalse();
        AssertThat(bake.TrySample(12f, 0.5f, out _)).IsFalse();
    }

    [TestCase]
    public void ABatchTakesTheBakeAtEachCopyAndKeepsItsColourOffTheGround()
    {
        var slots = Enumerable.Repeat(0.5f, 32).ToArray();
        var copies = new List<Transform3D> { new(Basis.Identity, new Vector3(10.5f, 3f, -2f)), new(Basis.Identity, new Vector3(90f, 3f, -2f)) };
        AssertThat(Bake().Apply(slots, 16, copies)).IsTrue();
        AssertThat(slots[11]).IsEqual(0.5f);
        AssertThat(slots[12]).IsEqualApprox(0.2f, 1e-4f);
        AssertThat(slots[15]).IsEqualApprox(1f, 1e-4f);
        AssertThat(slots[28]).IsEqual(0.5f);
        AssertThat(slots[31]).IsEqual(0.5f);
    }

    [TestCase]
    public void TheLightingGlobalsAreTheDrawnScenes()
    {
        // The Sanctuary as it was read: another scene's grey ambient, the room's own blue in its theme.
        var frame = new float[155];
        new[] { 0.3f, 0.3f, 0.3f, 1f, 0f, 1f, 0f, 0f }.CopyTo(frame, 0);
        new[] { 0.204f, 0.337f, 0.561f, 1f }.CopyTo(frame, 44);
        new[] { 0.114f, 0.106f, 0.286f, 0f }.CopyTo(frame, 52);
        new[] { 0f, 0f, -1f }.CopyTo(frame, 136);
        var block = new float[229];
        new[] { 0.8f, 0.9f, 1f, 0f }.CopyTo(block, 16);
        block[23] = 2.35f;
        Engine_ClassicFeed.OwnSceneLighting(frame, block);
        AssertThat(frame[2]).IsEqual(0.561f);
        AssertThat(frame[6]).IsEqual(-1f);
        AssertThat(frame[14]).IsEqual(0.286f);
        AssertThat(frame[149]).IsEqual(0.9f);
        AssertThat(frame[152]).IsEqual(2.35f);
    }

    [TestCase]
    public void ABlurRangeTheWrongWayRoundTakesNoBlur()
    {
        AssertThat(Engine_PostFxEffect.DofSlope(5.23f - 35.86f) < 0f).IsTrue();
        AssertThat(Engine_PostFxEffect.DofSlope(4f)).IsEqual(0.25f);
        AssertThat(Engine_PostFxEffect.DofSlope(0f)).IsEqualApprox(1e4f, 1f);
    }
}
