namespace Refii.Tests.Level;

using System;
using GdUnit4;
using Godot;
using Refii.Level;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>Fable 3's water: its eight constant rows, the ocean's height, and the scene reads of its stages.</summary>
[TestSuite]
public class ClassicWaterFable3Tests
{
    private static bool Near(Vector4 a, Vector4 b) => (a - b).Length() < 1e-5f;

    [TestCase]
    public void TheRowsAreTheTitlesFromItsOwnDefaults()
    {
        var phases = new Vector4(1f, 2f, 3f, 4f);
        var rows = new Vector4[Engine_ClassicWater.Fable3Rows];
        Engine_ClassicWater.Fable3Constants(Engine_ClassicThemeFable3.Default(), ref phases, 2f, true,
            new Vector3(5f, 6f, 7f), new Vector3(0f, 0.6f, -0.8f), rows);
        // Wave 1 runs to +y (turn 0) at 0.1 x 0.25, wave 2 to +x (a quarter) at 0.4 x 1, over 2 s.
        AssertThat(Near(rows[0], new Vector4(1f, 2.05f, 3.8f, 4f))).IsTrue();
        AssertThat(rows[0]).IsEqual(phases);
        AssertThat(Near(rows[1], new Vector4(0.25f, 1f, 0f, 0f))).IsTrue();
        AssertThat(Near(rows[2], new Vector4(0.4f, 5f, 0.5f, 1f))).IsTrue();
        AssertThat(Near(rows[3], new Vector4(0.1f, 0.1f, 128f, 0f))).IsTrue();
        AssertThat(Near(rows[4], new Vector4(0.25f, 0.125f, 0.1f, 0f))).IsTrue();
        AssertThat(Near(rows[5], new Vector4(0.02f, 1f / 3.98f, 0f, 0f))).IsTrue();
        AssertThat(rows[6]).IsEqual(new Vector4(0f, 0.6f, -0.8f, 0f));
        AssertThat(rows[7]).IsEqual(new Vector4(5f, 6f, 7f, 1f));
    }

    [TestCase]
    public void WithoutASunTheLightIsBlackFromAboveAndNoRowIsInfinite()
    {
        var phases = Vector4.Zero;
        var rows = new Vector4[Engine_ClassicWater.Fable3Rows];
        Engine_ClassicWater.Fable3Constants(new float[246], ref phases, 1f, false, Vector3.One, Vector3.One, rows);
        AssertThat(rows[6]).IsEqual(new Vector4(0f, 0f, 1f, 0f));
        AssertThat(rows[7]).IsEqual(Vector4.Zero);
        foreach (Vector4 row in rows)
        {
            AssertThat(row.IsFinite()).IsTrue();
        }
    }

    [TestCase]
    public void TheOceanSinksWithTheEyesDistance()
    {
        // Bodies at 10, the theme's offset 2: the plane is 12, less 0.1 to 3.
        AssertThat(MathF.Abs(Engine_ClassicWater.Fable3OceanHeight(10f, 2f, 12f) - 11.9f) < 1e-4f).IsTrue();
        AssertThat(MathF.Abs(Engine_ClassicWater.Fable3OceanHeight(10f, 2f, 42f) - 11f) < 1e-4f).IsTrue();
        AssertThat(MathF.Abs(Engine_ClassicWater.Fable3OceanHeight(10f, 2f, 500f) - 9f) < 1e-4f).IsTrue();
        AssertThat(MathF.Abs(Engine_ClassicWater.Fable3OceanHeight(10f, 2f, null) - 11.9f) < 1e-4f).IsTrue();
    }

    [TestCase]
    public void OnlyFable3sWaterStagesReadTheResolvedScene()
    {
        const string stage =
            "#include \"res://src/Engine/material/xenos_common.gdshaderinc\"\n" +
            "uniform sampler2D ps_g_RefractionDepthSampler : hint_default_black;\n" +
            "uniform sampler2D ps_g_RefractionSampler : hint_screen_texture, filter_linear, repeat_disable;\n" +
            "r6.xyz = xr_tfetch2D_screen(ps_g_RefractionSampler, r4.yz, vec2(0.0)).xyz;\n";
        foreach (string entry in new[] { "PIXEL_SHADER_WATER", "PIXEL_SHADER_WATER_MISTED", "PIXEL_SHADER_OCEAN_WATER" })
        {
            string adapted = Engine_ClassicWater.AdaptFable3Stage(entry, stage);
            AssertThat(adapted).Contains("ps_g_RefractionDepthSampler : hint_depth_texture, filter_nearest");
            AssertThat(adapted).Contains("ps_g_RefractionSampler : hint_screen_texture, filter_nearest");
            AssertThat(adapted).Contains("r6.xyz = xr_tfetch2D_screen_float10(ps_g_RefractionSampler, r4.yz");
            AssertThat(adapted.IndexOf("vec4 xr_float10_encode", StringComparison.Ordinal) >
                adapted.IndexOf("#include", StringComparison.Ordinal)).IsTrue();
        }
        // Fable 2's own names keep their text.
        AssertThat(Engine_ClassicWater.AdaptFable3Stage("PSHADER_OCEAN_WATER", stage)).IsEqual(stage);
        AssertThat(Engine_ClassicWater.AdaptFable3Stage("PIXEL_SHADER_WATER_Z_PASS", stage)).IsEqual(stage);
    }

    [TestCase]
    public void TheHeaviestDustTextureIsTaken()
    {
        var list = new float[17];
        AssertThat(Engine_ClassicThemeFable3.Heaviest(list)).IsEqual(0u);
        list[0] = BitConverter.UInt32BitsToSingle(2u);
        list[1] = 0.25f;
        list[2] = BitConverter.UInt32BitsToSingle(0x11112222u);
        list[3] = 0.75f;
        list[4] = BitConverter.UInt32BitsToSingle(0x33334444u);
        AssertThat(Engine_ClassicThemeFable3.Heaviest(list)).IsEqual(0x33334444u);
    }
}
