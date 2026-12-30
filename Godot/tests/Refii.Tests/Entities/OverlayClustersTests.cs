namespace Refii.Tests.Entities;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using GdUnit4;
using Godot;
using Refii.Entities;
using Refii.Host;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>Fable 3's scars, tattoos and Will lines: the title's draw rule and what the hook states.</summary>
[TestSuite]
public class OverlayClustersTests
{
    private static uint Key(string cluster) => Engine_MdlEngine47.Crc32Lh(cluster);

    [TestCase]
    public void AnEntryDrawsTheRegionsThatNameItsCluster()
    {
        const string back = "Hero_Thigh_Left;Overlay_Tattoo_Leg_Left;overlay_tattoo";
        AssertThat(Engine_OverlayClusters.Draws(back, Key("Overlay_Tattoo_Leg_Left"), null)).IsTrue();
        AssertThat(Engine_OverlayClusters.Draws(back, Key("Overlay_Tattoo_Leg_Right"), null)).IsFalse();
        // The skin's own region is never an overlay's, whatever the entry names.
        AssertThat(Engine_OverlayClusters.Draws("Hero_Thigh_Left", Key("Hero_Thigh_Left"), null)).IsFalse();
    }

    [TestCase]
    public void AGarmentOverTheSkinTakesTheOverlayWithIt()
    {
        const string leg = "Hero_Thigh_Left;Overlay_Tattoo_Leg_Left";
        uint key = Key("Overlay_Tattoo_Leg_Left");
        var trousers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Hero_Thigh_Left" };
        AssertThat(Engine_OverlayClusters.Draws(leg, key, trousers)).IsFalse();
        var gloves = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Hero_Hand_Left" };
        AssertThat(Engine_OverlayClusters.Draws(leg, key, gloves)).IsTrue();
        // Only the names that are not overlays are asked about (sub_82CA1538).
        var self = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Overlay_Tattoo_Leg_Left" };
        AssertThat(Engine_OverlayClusters.Draws(leg, key, self)).IsTrue();
    }

    [TestCase]
    public void TheOrdinaryDrawLeavesOverlayRegionsOut()
    {
        UInt128 mask = Engine_OverlayClusters.OverlayMask(new[] { "Hero_Head", "x;OVERLAY_Tattoo", "", "Overlay_Tattoo_Back" });
        AssertThat(mask == ((UInt128.One << 1) | (UInt128.One << 3))).IsTrue();
    }

    [TestCase]
    public void TheHooksWordsDecode()
    {
        uint F(float v) => BitConverter.SingleToUInt32Bits(v);
        var words = new uint[33];
        new uint[] { 1, 2, 3, 4, 5, 2, 0x10203040u, F(0.5f), F(0.25f), F(2f), F(1f) }.CopyTo(words, 11);
        HostBridge.GuestOverlayCluster[] read = HostBridge.DecodeOverlayClusters(words, 2);
        AssertThat(read.Length).IsEqual(2);
        AssertThat(read[1]).IsEqual(new HostBridge.GuestOverlayCluster(1, 2, 3, 4, 5, 2, 0x10203040u, 0.5f, 0.25f, 2f));
        // B G R A in memory.
        AssertThat(Engine_OverlayClusters.ColourOf(read[1].Colour)).IsEqual(new Vector3(0x30, 0x20, 0x10) / 255f);
    }

    [TestCase]
    public void AGlowRestatesOnlyTheColours()
    {
        var line = new HostBridge.GuestOverlayCluster(1, 2, 0, 4, 0, 1, 0xFF, 0f, 0f, 1f);
        AssertThat(Engine_OverlayClusters.SameShape(new[] { line }, new[] { line with { GlowB = 0.5f, Colour = 7 } })).IsTrue();
        AssertThat(Engine_OverlayClusters.SameShape(new[] { line }, new[] { line with { Diffuse = 5 } })).IsFalse();
        AssertThat(Engine_OverlayClusters.SameShape(new[] { line }, new[] { line, line })).IsFalse();
    }

    [TestCase]
    public void TheSecondUvSetReadsInBothWidths()
    {
        var data = new byte[24];
        BinaryPrimitives.WriteHalfBigEndian(data.AsSpan(4), (Half)0.5f);
        BinaryPrimitives.WriteHalfBigEndian(data.AsSpan(6), (Half)0.25f);
        BinaryPrimitives.WriteSingleBigEndian(data.AsSpan(8), 0.75f);
        BinaryPrimitives.WriteSingleBigEndian(data.AsSpan(12), 1f);
        float[] halves = Engine_MdlGeometry.DecodeOverlayUvs(data,
            new MdlMeshBuffer { VertexCount = 1, OverlayUvOffset = 4, OverlayUvStride = 4 })!;
        AssertThat(halves[0] == 0.5f && halves[1] == 0.25f).IsTrue();
        float[] floats = Engine_MdlGeometry.DecodeOverlayUvs(data,
            new MdlMeshBuffer { VertexCount = 1, OverlayUvOffset = 8, OverlayUvStride = 8 })!;
        AssertThat(floats[0] == 0.75f && floats[1] == 1f).IsTrue();
        AssertThat(Engine_MdlGeometry.DecodeOverlayUvs(data, new MdlMeshBuffer { VertexCount = 1 }) is null).IsTrue();
        AssertThat(Engine_MdlGeometry.DecodeOverlayUvs(data,
            new MdlMeshBuffer { VertexCount = 9, OverlayUvOffset = 8, OverlayUvStride = 8 }) is null).IsTrue();
    }

    [TestCase]
    public void TheClassicStageTakesThePartsStateAndItsOwnColour()
    {
        List<string> part = Engine_ClassicTokensFable3.StandardPixelTokens(2, 1, false, false, true, false, false, true, true, true);
        List<string> tattoo = Engine_ClassicTokensFable3.OverlayPixelTokens(part, 1);
        AssertThat(Engine_ClassicTokensFable3.Entry("PSHADER", Engine_ClassicTokensFable3.Overlay, tattoo))
            .IsEqual("PSHADER_OVERLAYCLUSTERMATERIAL_LGHTS1_MIST0_AMB2_SP1");
        AssertThat(Engine_ClassicTokensFable3.Entry("VSHADER", Engine_ClassicTokensFable3.Overlay,
                Engine_ClassicTokensFable3.OverlayVertexTokens(Engine_ClassicTokensFable3.StandardVertexTokens(2, false, true))))
            .IsEqual("VSHADER_OVERLAYCLUSTERMATERIAL_AMB2_SKN0_FIX0_SP1");
        uint red = Engine_ClassicTokensFable3.PixelBoolean(Engine_ClassicTokensFable3.AlphaBlendDiffuse);
        uint fresnel = Engine_ClassicTokensFable3.PixelBoolean(Engine_ClassicTokensFable3.DoFresnelLighting);
        AssertThat(Engine_ClassicTokensFable3.Booleans(tattoo) & (red | fresnel)).IsEqual(red | fresnel);
        AssertThat(Engine_ClassicTokensFable3.Booleans(Engine_ClassicTokensFable3.OverlayPixelTokens(part, 2)) & red).IsEqual(0u);

        const string stage = "ps = xr_const(xr_ps_constants, 48).z;";
        string adapted = Engine_ClassicBlockFable3.AdaptOverlayStage("PSHADER_OVERLAYCLUSTERMATERIAL_X", stage);
        AssertThat(adapted.EndsWith("ps = ps_g_OverlayColour.z;", StringComparison.Ordinal)).IsTrue();
        AssertThat(Engine_ClassicBlockFable3.AdaptOverlayStage("PSHADER_STANDARDMATERIAL_X", stage)).IsEqual(stage);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ACutOutOverlayIsAnOpaqueDraw()
    {
        (string cut, string cutDefines) = Engine_ClassicMaterial.OverlayState(0);
        AssertThat(cut.Contains("depth_draw_opaque", StringComparison.Ordinal)).IsTrue();
        AssertThat(cut.Contains("blend_", StringComparison.Ordinal)).IsFalse();
        AssertThat(cutDefines).IsEmpty();
        foreach (int mode in new[] { 1, 2, 3 })
        {
            string blended = Engine_ClassicMaterial.OverlayState(mode).RenderMode;
            AssertThat(blended.Contains(mode == 3 ? "blend_add" : "blend_mix", StringComparison.Ordinal)).IsTrue();
            AssertThat(blended.Contains("depth_draw_never", StringComparison.Ordinal)).IsTrue();
        }
    }
}
