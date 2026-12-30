namespace Refii.Tests.Material;

using System.Reflection;
using GdUnit4;
using Godot;
using Refii.Core;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>A parked region's nodes come back to the classic renderer's keepers (Engine_ClassicPark).</summary>
[TestSuite]
public class ClassicParkTests
{
    [TestCase]
    [RequireGodotRuntime]
    public void AParkedRegionsNodesAreLitAgain()
    {
        FieldInfo latched = typeof(Engine_RendererMode).GetField("_latched", BindingFlags.NonPublic | BindingFlags.Static)!;
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var region = new Node3D();
        var inside = new MeshInstance3D { Mesh = new BoxMesh() };
        var outside = new MeshInstance3D { Mesh = new BoxMesh() };
        region.AddChild(inside);
        Engine_RendererMode.ForceLatchForTest(false, true);
        latched.SetValue(null, true);
        try
        {
            root.AddChild(region);
            root.AddChild(outside);
            int before = Engine_ClassicLitInstances.Counts.Attached;
            Engine_ClassicLitInstances.Attach(inside);
            Engine_ClassicLitInstances.Attach(outside);
            AssertThat(Engine_ClassicLitInstances.Counts.Attached).IsEqual(before + 2);

            object? taken = Engine_ClassicPark.Take(region);
            root.RemoveChild(region);
            AssertThat(Engine_ClassicLitInstances.Counts.Attached).IsEqual(before + 1);

            root.AddChild(region);
            Engine_ClassicPark.Restore(taken);
            Engine_ClassicPark.Restore(taken);
            AssertThat(Engine_ClassicLitInstances.Counts.Attached).IsEqual(before + 2);
            // A second visit parks the same node again.
            AssertThat(Engine_ClassicPark.Take(region)).IsNotNull();
            AssertThat(Engine_ClassicLitInstances.Counts.Attached).IsEqual(before + 1);
        }
        finally
        {
            Engine_RendererMode.ResetForTest();
            region.QueueFree();
            outside.QueueFree();
        }
        AssertThat(Engine_ClassicPark.Take(outside)).IsNull();
    }
}
