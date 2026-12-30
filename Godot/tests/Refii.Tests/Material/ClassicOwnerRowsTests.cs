namespace Refii.Tests.Material;

using System;
using GdUnit4;
using Godot;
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
        AssertThat(Engine_ClassicOwnersFable3.For(0, 2, true)).IsEqual(Engine_ClassicOwnersFable3.Reads.Sphere);
        AssertThat(Engine_ClassicOwnersFable3.For(1, 2, true))
            .IsEqual(Engine_ClassicOwnersFable3.Reads.Ambient | Engine_ClassicOwnersFable3.Reads.Sphere);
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
