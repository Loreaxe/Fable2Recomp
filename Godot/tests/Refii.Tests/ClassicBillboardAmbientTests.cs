using System;
using System.Collections;
using System.Reflection;
using GdUnit4;
using Godot;
using Refii.Level;
using Refii.Models;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// The ambient a far tree's impostor is captured under belongs to the kind, not to whichever of
/// its placements streamed in first: one that states no environment left every card unlit.
/// </summary>
[TestSuite]
public sealed class ClassicBillboardAmbientTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public;

    [TestCase]
    [RequireGodotRuntime]
    public void ThePlacementThatStreamsInFirstDoesNotDecideTheCaptureAmbient()
    {
        Node root = ((SceneTree)Engine.GetMainLoop()).Root;
        MeshInstance3D none = Single(null), one = Single(new Vector4(0.2f, 0.3f, 0.1f, 1f));
        MultiMeshInstance3D unlit = Batch(new Color(0f, 0f, 0f)), lit = Batch(new Color(0.4f, 0.1f, 0.3f), new Color(0f, 0f, 0f));
        GeometryInstance3D[] all = { none, one, unlit, lit };
        foreach (GeometryInstance3D node in all)
        {
            root.AddChild(node);
        }
        try
        {
            var expected = new Vector4(0.3f, 0.2f, 0.2f, 1f);
            Near(Ambient(none, one, unlit, lit), expected);
            Near(Ambient(unlit, none, lit, one), expected);
            Near(Ambient(lit, one, none, unlit), expected);
            Near(Ambient(none, unlit), Vector4.Zero);
        }
        finally
        {
            foreach (GeometryInstance3D node in all)
            {
                node.Free();
            }
        }
    }

    /// <summary>The debug channel's read of the far trees answers with nothing captured yet.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public void TheFarTreesDescribeThemselvesBeforeAnythingIsDrawn()
    {
        var billboards = new Engine_ClassicBillboards();
        try
        {
            var read = billboards.Describe("user://unused.exr");
            AssertThat(((ICollection)read["kinds"]!).Count).IsEqual(0);
            AssertThat(read["picture"]).IsNull();
            AssertThat(System.Text.Json.JsonSerializer.Serialize(read)).Contains("inScattering");
        }
        finally
        {
            billboards.Free();
        }
    }

    /// <summary>A cell's mean is over the texels the cards' cut keeps, not the empty ones round them.</summary>
    [TestCase]
    public void ACellsMeanColourLeavesOutTheTexelsTheCutDrops()
    {
        // Two cells of 2 x 1: the first half covered, the second empty.
        float[] texels = { 0.2f, 0.4f, 0.6f, 1f, 9f, 9f, 9f, 0.1f, 5f, 5f, 5f, 0f, 5f, 5f, 5f, 0f };
        double[] first = Engine_ClassicBillboards.CoveredMean(texels, 4, new Rect2I(0, 0, 2, 1));
        AssertThat((float)first[0]).IsEqualApprox(0.2f, 1e-5f);
        AssertThat((float)first[2]).IsEqualApprox(0.6f, 1e-5f);
        AssertThat(first[3]).IsEqual(0.5);
        AssertThat(Engine_ClassicBillboards.CoveredMean(texels, 4, new Rect2I(2, 0, 2, 1))[3]).IsEqual(0.0);
    }

    /// <summary>
    /// A batch near a lamp puts its light group's variant on the mesh every copy shares; the
    /// capture stands under the frame's lights, so it takes the material the variant was made from.
    /// </summary>
    [TestCase]
    [RequireGodotRuntime]
    public void TheCaptureTakesTheModelsOwnMaterialNotALampsVariant()
    {
        var own = new ShaderMaterial { Shader = new Shader { Code = "shader_type spatial; render_mode unshaded;" } };
        own.SetMeta(Engine_ClassicMaterial.ClassicMeta, true);
        var lamp = new ShaderMaterial { Shader = new Shader { Code = "shader_type spatial; render_mode unshaded, cull_disabled;" } };
        lamp.SetMeta(Engine_ClassicMaterial.ClassicMeta, true);
        lamp.SetMeta(Engine_ClassicMaterial.GroupVariantMeta, true);
        lamp.SetMeta(Engine_ClassicMaterial.GroupSourceMeta, own);
        var billboards = new Engine_ClassicBillboards();
        try
        {
            MethodInfo capture = typeof(Engine_ClassicBillboards).GetMethod("CaptureMaterial", Hidden)!;
            var fromLamp = (ShaderMaterial)capture.Invoke(billboards, new object[] { lamp })!;
            AssertThat(fromLamp.Shader == own.Shader).IsTrue();
            AssertThat(ReferenceEquals(capture.Invoke(billboards, new object[] { own }), fromLamp)).IsTrue();
        }
        finally
        {
            billboards.Free();
        }
    }

    private static MeshInstance3D Single(Vector4? ambient)
    {
        var node = new MeshInstance3D();
        if (ambient is { } stated)
        {
            State(node, stated);
        }
        return node;
    }

    private static MultiMeshInstance3D Batch(params Color[] colours)
    {
        const int stride = 16;
        var batch = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = colours.Length,
        };
        var slots = new float[stride * colours.Length];
        for (int i = 0; i < colours.Length; i++)
        {
            (slots[i * stride + 12], slots[i * stride + 13], slots[i * stride + 14]) = (colours[i].R, colours[i].G, colours[i].B);
        }
        Engine_PropShadow.RecordBuiltColors(batch, slots, stride, colours.Length);
        var node = new MultiMeshInstance3D { Multimesh = batch };
        State(node, new Vector4(1f, 1f, 1f, 2f));
        return node;
    }

    /// <summary>The node's tree ambient as Engine_ClassicTransfer.ApplyTreeAmbient records it.</summary>
    private static void State(GeometryInstance3D node, Vector4 ambient)
    {
        object states = typeof(Engine_ClassicTransfer).GetField("TreeStates", Hidden)!.GetValue(null)!;
        object state = states.GetType().GetMethod("GetOrCreateValue")!.Invoke(states, new object[] { node })!;
        Set(state, "Ambient", ambient);
        Set(state, "Overrides", new ShaderMaterial?[1]);
    }

    private static void Set(object on, string name, object value)
    {
        Type type = on.GetType();
        if (type.GetField(name, Hidden) is { } field)
        {
            field.SetValue(on, value);
            return;
        }
        type.GetProperty(name, Hidden)!.SetValue(on, value);
    }

    private static Vector4 Ambient(params GeometryInstance3D[] sources)
    {
        Type type = typeof(Engine_ClassicBillboards).GetNestedType("Kind", BindingFlags.NonPublic)!;
        object kind = Activator.CreateInstance(type, true)!;
        var list = (IList)type.GetField("Sources", Hidden)!.GetValue(kind)!;
        foreach (GeometryInstance3D source in sources)
        {
            list.Add(source);
        }
        return (Vector4)typeof(Engine_ClassicBillboards).GetMethod("CaptureAmbient", Hidden)!.Invoke(null, new[] { kind })!;
    }

    private static void Near(Vector4 value, Vector4 expected) =>
        AssertThat(value.DistanceTo(expected) < 1e-4f).OverrideFailureMessage($"{value}, expected {expected}").IsTrue();
}
