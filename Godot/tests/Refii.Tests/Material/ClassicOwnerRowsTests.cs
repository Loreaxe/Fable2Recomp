namespace Refii.Tests.Material;

using System;
using GdUnit4;
using Godot;
using Refii.Lighting;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>What Fable 3's translated stages read of the placement they draw (Engine_ClassicOwnerRows).</summary>
[TestSuite]
public class ClassicOwnerRowsTests
{
    private static Vector3[] Set(float first)
    {
        var set = new Vector3[Engine_ClassicOwnerRows.Harmonics];
        for (int i = 0; i < set.Length; i++)
        {
            set[i] = new Vector3(first + i, -i, i * 0.5f);
        }
        return set;
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ARowHoldsNineHarmonicsAndTheSphere()
    {
        int row = Engine_ClassicOwnerRows.Acquire();
        AssertThat(row).IsGreater(0);
        Engine_ClassicOwnerRows.Write(row, Set(3f), new Vector4(1f, 2f, 3f, 4f));
        AssertThat(Engine_ClassicOwnerRows.Read(row, 0)).IsEqual(new Vector4(3f, 0f, 0f, 0f));
        AssertThat(Engine_ClassicOwnerRows.Read(row, 8)).IsEqual(new Vector4(11f, -8f, 4f, 0f));
        AssertThat(Engine_ClassicOwnerRows.Read(row, 9)).IsEqual(new Vector4(1f, 2f, 3f, 4f));

        // An owner without a sample draws with zeros, as the title's default set.
        Engine_ClassicOwnerRows.Write(row, default, new Vector4(1f, 2f, 3f, 4f));
        AssertThat(Engine_ClassicOwnerRows.Read(row, 0)).IsEqual(Vector4.Zero);
        AssertThat(Engine_ClassicOwnerRows.Read(row, 9)).IsEqual(new Vector4(1f, 2f, 3f, 4f));
        Engine_ClassicOwnerRows.Release(row, 1);
        AssertThat(Engine_ClassicOwnerRows.Read(row, 9)).IsEqual(Vector4.Zero);
        AssertThat(Engine_ClassicOwnerRows.Acquire()).IsEqual(row);
        Engine_ClassicOwnerRows.Release(row, 1);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ABatchsRowsFollowEachOtherAcrossLayers()
    {
        const int copies = 2500;
        int row = Engine_ClassicOwnerRows.Acquire(copies);
        for (int i = 0; i < copies; i++)
        {
            Engine_ClassicOwnerRows.Write(row + i, Set(i), Vector4.One);
        }
        bool all = true;
        for (int i = 0; i < copies; i++)
        {
            all &= Engine_ClassicOwnerRows.Read(row + i, 0).X == i && Engine_ClassicOwnerRows.Read(row + i, 8).X == i + 8;
        }
        AssertThat(all).IsTrue();
        // Row 0 is nobody's.
        Engine_ClassicOwnerRows.Write(0, Set(9f), Vector4.One);
        AssertThat(Engine_ClassicOwnerRows.Read(0, 0)).IsEqual(Vector4.Zero);
        Engine_ClassicOwnerRows.Release(row, copies);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void OnlyAModeOneMeshTakesASample()
    {
        AssertThat(Engine_ClassicOwnersFable3.For(1, 2, false)).IsEqual(Engine_ClassicOwnersFable3.Reads.Ambient);
        AssertThat(Engine_ClassicOwnersFable3.For(0, 2, false)).IsEqual(Engine_ClassicOwnersFable3.Reads.None);
        AssertThat(Engine_ClassicOwnersFable3.For(2, 1, false)).IsEqual(Engine_ClassicOwnersFable3.Reads.None);
        AssertThat(Engine_ClassicOwnersFable3.For(2, 0, false, true)).IsEqual(Engine_ClassicOwnersFable3.Reads.Specular);
        AssertThat(Engine_ClassicOwnersFable3.For(0, 2, true)).IsEqual(Engine_ClassicOwnersFable3.Reads.Sphere);
        AssertThat(Engine_ClassicOwnersFable3.For(1, 2, true))
            .IsEqual(Engine_ClassicOwnersFable3.Reads.Ambient | Engine_ClassicOwnersFable3.Reads.Sphere);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ARowSaysWhetherItHasLamps()
    {
        int row = Engine_ClassicOwnerRows.Acquire();
        Engine_ClassicOwnerRows.Write(row, Set(3f), Vector4.One, Set(5f));
        AssertThat(Engine_ClassicOwnerRows.Read(row, 0)).IsEqual(new Vector4(3f, 0f, 0f, 0f));
        AssertThat(Engine_ClassicOwnerRows.Read(row, Engine_ClassicOwnerRows.Lamps)).IsEqual(new Vector4(5f, 0f, 0f, 1f));
        AssertThat(Engine_ClassicOwnerRows.Read(row, Engine_ClassicOwnerRows.Specular - 1).X).IsEqual(13f);
        Engine_ClassicOwnerRows.Write(row, Set(3f), Vector4.One);
        AssertThat(Engine_ClassicOwnerRows.Read(row, Engine_ClassicOwnerRows.Lamps)).IsEqual(Vector4.Zero);
        Engine_ClassicOwnerRows.Release(row, 1);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ThePixelStageReadsItsLampsFromTheRow()
    {
        string vertex = Vertex;
        string pixel = "uniform vec4 ps_g_DynamicSHConstants[9];\nvoid fragment()\n{\n\tr0 = ps_g_DynamicSHConstants[8];\n}\n";
        Engine_ClassicOwnerRows.Adapt(ref vertex, ref pixel);
        AssertThat(pixel.Contains("uniform vec4 ps_g_DynamicSHConstants", StringComparison.Ordinal)).IsFalse();
        int filled = pixel.IndexOf("xr_owner_at(10 + lamp, v_xr_lamps)", StringComparison.Ordinal);
        AssertThat(filled > pixel.IndexOf('{') && filled < pixel.IndexOf("r0 =", StringComparison.Ordinal)).IsTrue();
        int declared = vertex.IndexOf("varying flat int v_xr_lamps;", StringComparison.Ordinal);
        int written = vertex.IndexOf("v_xr_lamps = xr_owner_lamps(10, INSTANCE_ID);", StringComparison.Ordinal);
        AssertThat(declared >= 0 && declared < vertex.IndexOf("void vertex()", StringComparison.Ordinal)).IsTrue();
        AssertThat(written > declared && written < vertex.IndexOf("\tPOSITION", StringComparison.Ordinal)).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ARowHoldsTheTwoLampsOfItsHighlights()
    {
        var rows = new Vector4[Engine_ClassicBakedLamps.SpecularRows];
        rows[0] = new Vector4(1f, 2f, 3f, 1f);
        rows[7] = new Vector4(-1f, 0.5f, 1f, 2f);
        int row = Engine_ClassicOwnerRows.Acquire();
        Engine_ClassicOwnerRows.Write(row, default, Vector4.One, default, rows);
        AssertThat(Engine_ClassicOwnerRows.Read(row, Engine_ClassicOwnerRows.Lamps)).IsEqual(Vector4.Zero);
        AssertThat(Engine_ClassicOwnerRows.Read(row, Engine_ClassicOwnerRows.Specular)).IsEqual(rows[0]);
        AssertThat(Engine_ClassicOwnerRows.Read(row, Engine_ClassicOwnerRows.Registers - 1)).IsEqual(rows[7]);
        Engine_ClassicOwnerRows.Release(row, 1);

        string vertex = Vertex;
        string pixel = "uniform vec4 ps_g_SpecularLights[8];\nuniform vec4 ps_g_DynamicSHConstants[9];\nvoid fragment()\n{\n\tr0 = ps_g_SpecularLights[7];\n}\n";
        Engine_ClassicOwnerRows.Adapt(ref vertex, ref pixel);
        AssertThat(pixel.Contains("uniform vec4 ps_g_", StringComparison.Ordinal)).IsFalse();
        AssertThat(pixel.Contains("xr_owner_at(19 + lamp, v_xr_shine)", StringComparison.Ordinal)).IsTrue();
        AssertThat(vertex.Contains("v_xr_shine = xr_owner_lamps(19, INSTANCE_ID);", StringComparison.Ordinal)).IsTrue();
        AssertThat(vertex.Contains("v_xr_lamps = xr_owner_lamps(10, INSTANCE_ID);", StringComparison.Ordinal)).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void TheHighlightsComeFromTheTwoNearestLampsThatTouchTheOwner()
    {
        Engine_LevelLights.ResolvedLightInstance Light(uint entity, Vector3 at, float range, bool spot = false) => new(entity, 0, entity,
            new Engine_LevelLights.LightPlacement(Vector3.One, 2f, range, spot ? Engine_LevelLights.LightTypeSpot : Engine_LevelLights.LightTypePoint,
                Mathf.Pi / 3f, 0f, 0f, false, true, string.Empty, 0f, 0f, 0f, Baked: true), new Transform3D(Basis.Identity, at), "lamp");
        var region = new Node3D { Position = new Vector3(5000f, 0f, 0f) };
        // The nearest does not reach the box; of the other three the two nearest count.
        region.AddChild(Engine_ClassicBakedLampSet.Of(new[]
        {
            Light(1, new Vector3(0f, 2f, 0f), 0.5f), Light(2, new Vector3(0f, 9f, 0f), 20f),
            Light(3, new Vector3(0f, 4f, 0f), 8f, true), Light(4, new Vector3(0f, 3f, 0f), 4f),
        }));
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        root.AddChild(region);
        Vector3 centre = Refii.Core.Engine_GuestCoords.GodotToGuest(new Vector3(5000f, 0f, 0f));
        var rows = new Vector4[Engine_ClassicBakedLamps.SpecularRows];
        int found = Engine_ClassicBakedLamps.Nearest(centre, new Aabb(centre - Vector3.One, Vector3.One * 2f), rows);
        int none = Engine_ClassicBakedLamps.Nearest(new Vector3(0f, 0f, 900f), new Aabb(new Vector3(0f, 0f, 900f), Vector3.One), new Vector4[8]);
        root.RemoveChild(region);
        region.Free();
        AssertThat(found).IsEqual(2);
        AssertThat(none).IsEqual(0);
        AssertThat(rows[0].Z).IsEqualApprox(3f, 1e-3f);
        AssertThat(rows[1].Z).IsEqualApprox(4f, 1e-3f);
        AssertThat(rows[2]).IsEqual(new Vector4(2f, 2f, 2f, 0f));
        AssertThat(rows[4]).IsEqual(new Vector4(1f, 1f, 0.25f, 0.125f));
        // A point shines all around; a spot by its cone, along Godot's +Z here: the guest's +y.
        AssertThat(rows[5]).IsEqual(Vector4.Zero);
        AssertThat(rows[6].Y).IsEqualApprox(-1f, 1e-4f);
        AssertThat(rows[7].X).IsEqual(-1f);
        AssertThat(rows[7].Z).IsEqual(1f);
        AssertThat(rows[7].W).IsEqualApprox(1f / (1f - rows[7].Y), 1e-4f);
    }

    [TestCase]
    public void ALampIsFoldedByItsDirectionAndDistance()
    {
        var into = new Vector3[Engine_ClassicOwnerRows.Harmonics];
        var lamp = new Engine_ClassicBakedLamps.Lamp(new Vector3(0f, 0f, 2f), new Vector3(1f, 0.5f, 0f), 8f, false, default, -1f);
        AssertThat(Engine_ClassicBakedLamps.Add(lamp, Vector3.Zero, into)).IsTrue();
        // Three quarters of it are left at a quarter of its range; it stands on the guest's z.
        AssertThat(into[0].X).IsEqualApprox(0.75f * 0.8862269f, 1e-5f);
        AssertThat(into[0].Y).IsEqualApprox(into[0].X * 0.5f, 1e-6f);
        AssertThat(into[2].X).IsEqualApprox(0.75f * 1.0233267f, 1e-5f);
        AssertThat(into[6].X).IsEqualApprox(0.75f * 2f * 0.2477080f, 1e-5f);
        foreach (int empty in new[] { 1, 3, 4, 5, 7, 8 })
        {
            AssertThat(into[empty].Length()).IsEqualApprox(0f, 1e-6f);
        }
        // Out of range, and too dim to count: nothing.
        AssertThat(Engine_ClassicBakedLamps.Add(lamp, new Vector3(0f, 0f, -6f), into)).IsFalse();
        AssertThat(Engine_ClassicBakedLamps.Add(lamp with { Colour = new Vector3(0.0035f, 0f, 0f) }, Vector3.Zero, into)).IsFalse();
    }

    [TestCase]
    public void ASpotFoldsOnlyInsideItsCone()
    {
        var into = new Vector3[Engine_ClassicOwnerRows.Harmonics];
        var spot = new Engine_ClassicBakedLamps.Lamp(new Vector3(0f, 0f, 2f), Vector3.One, 8f, true, new Vector3(0f, 0f, -1f), 0.5f);
        AssertThat(Engine_ClassicBakedLamps.Add(spot, Vector3.Zero, into)).IsTrue();
        AssertThat(into[0].X).IsEqualApprox(0.75f * 0.8862269f, 1e-5f);
        AssertThat(Engine_ClassicBakedLamps.Add(spot with { Direction = new Vector3(0f, 0f, 1f) }, Vector3.Zero, into)).IsFalse();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ARegionsLampsComeAndGoWithIt()
    {
        Engine_LevelLights.ResolvedLightInstance Light(uint entity, bool baked, bool active, Vector3 at) => new(entity, 0, entity,
            new Engine_LevelLights.LightPlacement(Vector3.One, 1f, 8f, Engine_LevelLights.LightTypePoint, 0f, 0f, 0f, false,
                active, string.Empty, 0f, 0f, 0f, Baked: baked), new Transform3D(Basis.Identity, at), "lamp");
        var into = new Vector3[Engine_ClassicOwnerRows.Harmonics];
        AssertThat(Engine_ClassicBakedLampSet.Of(new[] { Light(1, false, true, Vector3.Zero), Light(2, true, false, Vector3.Zero) }) is null).IsTrue();
        var region = new Node3D { Position = new Vector3(100f, 0f, 0f) };
        region.AddChild(Engine_ClassicBakedLampSet.Of(new[] { Light(1, false, true, Vector3.Zero), Light(2, true, true, new Vector3(0f, 2f, 0f)) }));
        int before = Engine_ClassicBakedLamps.Count;
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        root.AddChild(region);
        AssertThat(Engine_ClassicBakedLamps.Count).IsEqual(before + 1);
        // Two metres above the region's origin is two along the guest's z.
        AssertThat(Engine_ClassicBakedLamps.Gather(Refii.Core.Engine_GuestCoords.GodotToGuest(new Vector3(100f, 0f, 0f)), into)).IsEqual(1);
        AssertThat(into[2].X).IsEqualApprox(0.75f * 1.0233267f, 1e-4f);
        root.RemoveChild(region);
        AssertThat(Engine_ClassicBakedLamps.Count).IsEqual(before);
        AssertThat(Engine_ClassicBakedLamps.Gather(Refii.Core.Engine_GuestCoords.GodotToGuest(new Vector3(100f, 0f, 0f)), into)).IsEqual(0);
        region.Free();
    }

    [TestCase]
    public void AMeshThatTakesTheLampsAsksForThem()
    {
        AssertThat(Engine_ClassicOwnersFable3.TakesLamps(1, 2)).IsTrue();
        AssertThat(Engine_ClassicOwnersFable3.TakesLamps(0, 2)).IsFalse();
        AssertThat(Engine_ClassicOwnersFable3.TakesLamps(2, 3)).IsFalse();
        var part = Engine_ClassicTokensFable3.StandardPixelTokens(2, 1, false, false, false, false, true, false, false, false);
        AssertThat(Engine_ClassicTokensFable3.OverlayPixelTokens(part, 0).Contains("SH1")).IsTrue();
    }

    private const string Vertex =
        "uniform vec4 vs_g_PRTConstants[9];\nvoid vertex() {\n" +
        "\tr0 = vs_g_PRTConstants[0] + vs_g_PRTConstants[8];\n\tPOSITION = XR_D3D_CLIP * o0;\n}\n";

    [TestCase]
    [RequireGodotRuntime]
    public void TheStageReadsItsHarmonicsFromTheRow()
    {
        string vertex = Vertex, pixel = "void fragment() { x = 1.0; }";
        Engine_ClassicOwnerRows.Adapt(ref vertex, ref pixel);
        AssertThat(vertex.Contains("vs_g_PRTConstants", StringComparison.Ordinal)).IsFalse();
        AssertThat(vertex.Contains("xr_owner(0, INSTANCE_ID) + xr_owner(8, INSTANCE_ID)", StringComparison.Ordinal)).IsTrue();
        AssertThat(vertex.Contains("v_xr_fresnel", StringComparison.Ordinal)).IsFalse();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AFresnelStageScalesItsStrengthByTheOwnersWeight()
    {
        string vertex = Vertex, pixel = "void fragment() { x = ps_g_FresnelLightingPSConstants[0].z * y; }";
        Engine_ClassicOwnerRows.Adapt(ref vertex, ref pixel);
        AssertThat(pixel).IsEqual("void fragment() { x = (ps_g_FresnelLightingPSConstants[0].z * v_xr_fresnel) * y; }");
        int declared = vertex.IndexOf("varying flat float v_xr_fresnel;", StringComparison.Ordinal);
        int written = vertex.IndexOf("v_xr_fresnel = xr_fresnel_weight(", StringComparison.Ordinal);
        AssertThat(declared >= 0 && declared < vertex.IndexOf("void vertex()", StringComparison.Ordinal)).IsTrue();
        AssertThat(written > declared && written < vertex.IndexOf("\tPOSITION", StringComparison.Ordinal)).IsTrue();
    }

    [TestCase]
    public void TheFresnelTermFadesOverTheThemesRange()
    {
        var plain = Engine_ClassicFresnelFable3.Falloff(1f, 100f, 100f);
        AssertThat(Engine_ClassicFresnelFable3.Weight(plain, -2f)).IsEqual(1f);
        AssertThat(Engine_ClassicFresnelFable3.Weight(plain, 99f)).IsEqual(1f);
        AssertThat(Engine_ClassicFresnelFable3.Weight(plain, 99.5f)).IsEqualApprox(0.5f, 1e-4f);
        AssertThat(Engine_ClassicFresnelFable3.Weight(plain, 100f)).IsEqual(0f);
        var scaled = Engine_ClassicFresnelFable3.Falloff(2f, 10f, 30f);
        AssertThat(Engine_ClassicFresnelFable3.Weight(scaled, 5f)).IsEqual(2f);
        AssertThat(Engine_ClassicFresnelFable3.Weight(scaled, 20f)).IsEqualApprox(1f, 1e-4f);
        // An end below a metre counts as one.
        AssertThat(Engine_ClassicFresnelFable3.Falloff(1f, 0f, 0f)).IsEqual((1f, 1f, 1f));
    }
}
