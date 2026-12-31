using System;
using System.Buffers.Binary;
using GdUnit4;
using Godot;
using Refii.Level;
using Refii.Models;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// What lights a repeated plant (grass, bracken, heather): the header's box and gradient, the shader
/// family its header byte picks, its tangents and its instance bake. The headers are written here.
/// </summary>
[TestSuite]
public sealed class RepeatedPlantLightingTests
{
    private static void Write(byte[] data, int at, float value) =>
        BinaryPrimitives.WriteSingleBigEndian(data.AsSpan(at), value);

    /// <summary>A bare 104-byte header: box z 0 to 0.5, gradient 1.0 at the top and 0.5 at the bottom.</summary>
    private static byte[] Header(byte kind, bool repeated)
    {
        var data = new byte[104];
        "MeshFile"u8.CopyTo(data);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), 36);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12), 88);
        float[] box = { -0.2f, -0.2f, 0f, 0.2f, 0.2f, 0.5f };
        for (int i = 0; i < 6; i++)
        {
            Write(data, 32 + (i * 4), box[i]);
        }

        float[] sphere = { 0.1f, -0.1f, 0.25f, 0.4f };
        for (int i = 0; i < 4; i++)
        {
            Write(data, 16 + (i * 4), sphere[i]);
        }

        data[76] = kind;
        data[77] = 1;
        data[78] = repeated ? (byte)1 : (byte)0;
        Write(data, 90, 1f);
        Write(data, 94, 0.5f);
        return data;
    }

    private static MdlInfo Info(byte kind, bool repeated)
    {
        bool parsed = Engine_MdlData.TryParseInfo(Header(kind, repeated), "plant.mdl", out MdlInfo info, out _);
        AssertThat(parsed).IsTrue();
        return info;
    }

    [TestCase]
    public void TheGradientRampsOverTheHeadersBox()
    {
        MdlInfo info = Info(4, true);
        AssertThat(info.Repeated).IsTrue();
        AssertThat(info.FileBoundingBox.Length).IsEqual(6);
        AssertThat(info.FileBoundingBox[5]).IsEqual(0.5f);
        Vector4 gradient = Engine_MdlMaterial.NormalGradient(info);
        AssertThat(gradient.X).IsEqual(1f);
        AssertThat(gradient.Z).IsEqualApprox(0.5f, 1e-5f);
        AssertThat((0.5f * gradient.Y) + gradient.Z).IsEqualApprox(1f, 1e-5f);
    }

    /// <summary>A far tree's card is sized by it; without it the mesh's box stood in, half as large again.</summary>
    [TestCase]
    public void TheHeadersSphereIsReadForAModelTheStrictReaderRefuses()
    {
        float[] sphere = Info(2, false).FileBoundingSphere;
        AssertThat(sphere.Length).IsEqual(4);
        AssertThat(sphere[2]).IsEqual(0.25f);
        AssertThat(sphere[3]).IsEqual(0.4f);
    }

    [TestCase]
    public void TheRepeatedByteAndNotTheKindPicksTheRepeatedFamily()
    {
        AssertThat(Engine_ShaderFamily.Resolve(Info(0, true))).IsEqual(ShaderFamily.Scatter);
        AssertThat(Engine_ShaderFamily.Resolve(Info(0, false))).IsEqual(ShaderFamily.Standard);
        AssertThat(Engine_ShaderFamily.Resolve(Info(4, true))).IsEqual(ShaderFamily.Grass);
        AssertThat(Engine_ShaderFamily.Resolve(Info(1, false))).IsEqual(ShaderFamily.TreeTrunk);
    }

    /// <summary>Plants that share their textures but not their gradient are not one material.</summary>
    [TestCase]
    public void TheMaterialKeyHoldsTheGradient()
    {
        var material = new MdlMaterial();
        MdlInfo a = Info(4, true), b = Info(4, true);
        a.MeshBuffers.Add(new MdlMeshBuffer { IsFoliagePath = true });
        b.MeshBuffers.Add(new MdlMeshBuffer { IsFoliagePath = true });
        AssertThat(Engine_MdlMaterial.BuildSharedKey(material, a, true)).IsEqual(Engine_MdlMaterial.BuildSharedKey(material, b, true));
        b.NormalGradientBottom = 0.8f;
        AssertThat(Engine_MdlMaterial.BuildSharedKey(material, a, true)).IsNotEqual(Engine_MdlMaterial.BuildSharedKey(material, b, true));
    }

    [TestCase]
    public void AFoliageVertexStatesItsTangent()
    {
        var data = new byte[48];
        for (int i = 0; i < 12; i++)
        {
            Write(data, i * 4, i + 1f);
        }

        var buffer = new MdlMeshBuffer { IsFoliagePath = true, VertexCount = 1, VertexOffset = 0, FoliageVertexStride = 48 };
        AssertThat(Engine_MdlFoliage.TryDecodeVertices(data, buffer, out _, out _, out float[]? normals, out float[]? tangents)).IsTrue();
        AssertThat(normals!).ContainsExactly(4f, 5f, 6f);
        AssertThat(tangents!).ContainsExactly(9f, 10f, 11f, 12f);
    }

    /// <summary>Under the classic renderer only plants and trees stay in batches; the modern one is as it was.</summary>
    [TestCase]
    public void ClassicStaticPropsLeaveTheirBatches()
    {
        AssertThat(Engine_LevelProps.ClassicDrawsAlone(true, false, false, PropModelClass.Static)).IsTrue();
        AssertThat(Engine_LevelProps.ClassicDrawsAlone(true, false, true, PropModelClass.Repeated)).IsFalse();
        AssertThat(Engine_LevelProps.ClassicDrawsAlone(true, false, false, PropModelClass.Tree)).IsFalse();
        AssertThat(Engine_LevelProps.ClassicDrawsAlone(true, true, false, PropModelClass.Static)).IsFalse();
        AssertThat(Engine_LevelProps.ClassicDrawsAlone(false, false, false, PropModelClass.Static)).IsFalse();
    }

    /// <summary>A tree without the canopy slot shows its front faces only, as a standard surface does.</summary>
    [TestCase]
    public void OnlyCanopyTreesShowBothSides()
    {
        AssertThat(Engine_ClassicMaterial.DrawsBothSides("TREEMATERIAL", new[] { "TRUNK1" }, true, false)).IsFalse();
        AssertThat(Engine_ClassicMaterial.DrawsBothSides("TREEMATERIAL", Array.Empty<string>(), true, false)).IsTrue();
        AssertThat(Engine_ClassicMaterial.DrawsBothSides("REPEATEDMATERIAL", Array.Empty<string>(), true, false)).IsFalse();
        AssertThat(Engine_ClassicMaterial.DrawsBothSides("STANDARDMATERIAL", Array.Empty<string>(), true, false)).IsFalse();
    }

    /// <summary>A Fable 3 canopy keeps the view's culling: many of its leaves are modelled once for each side.</summary>
    [TestCase]
    public void AFable3CanopyShowsItsFrontOnly()
    {
        AssertThat(Engine_ClassicMaterial.DrawsBothSides("TREEMATERIAL", Array.Empty<string>(), true, true)).IsFalse();
        AssertThat(Engine_ClassicMaterial.DrawsBothSides("TREEMATERIAL", new[] { "TRUNK1" }, true, true)).IsFalse();
    }

    /// <summary>A prop's cloth stands in the lighting zone of the prop it hangs from.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public void ClothNamesItsOwnersRecord()
    {
        var owner = new MeshInstance3D();
        var cloth = new Refii.Physics.Engine_ClothBody();
        var other = new MeshInstance3D();
        try
        {
            owner.SetMeta(Engine_PropStreamer.RecordMeta, 0x1234L);
            owner.AddChild(cloth);
            owner.AddChild(other);
            AssertThat(Engine_ClassicZones.Identify(cloth).Record).IsEqual(0x1234u);
            AssertThat(Engine_ClassicZones.Identify(other).Record).IsEqual(0u);
        }
        finally
        {
            owner.Free();
        }
    }

    /// <summary>The classic stage reads the instance bake through the define, which Godot compiles.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public void TheRepeatedStageTakesTheBatchsGammaOff()
    {
        string stage = Engine_ClassicShaders.RepeatedBake("r3.yzw = COLOR.xyz; v_color0 = r3;");
        AssertThat(stage).IsEqual("r3.yzw = XR_REPEATED_BAKE(COLOR).xyz; v_color0 = r3;");
        using var shader = new Shader
        {
            Code = "shader_type spatial;\nrender_mode unshaded;\n" + Engine_ClassicMaterial.RepeatedBakeDefines +
                "\nvarying vec4 v_color0;\nuniform float marker = 1.0;\nvoid vertex() {\n\tvec4 r3 = vec4(marker);\n\t" + stage +
                "\n}\nvoid fragment() { ALBEDO = v_color0.yzw; }\n",
        };
        AssertThat(shader.GetShaderUniformList().Count != 0).IsTrue();
    }
}
