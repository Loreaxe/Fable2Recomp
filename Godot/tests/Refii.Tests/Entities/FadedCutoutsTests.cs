using System.Collections.Generic;
using GdUnit4;
using Godot;
using Refii.Entities;
using Refii.Models;
using static GdUnit4.Assertions;

namespace Refii.Tests.Entities;

[TestSuite]
[RequireGodotRuntime]
public sealed class FadedCutoutsTests
{
    [TestCase]
    public void KeptDepthFollowsTheWorldsCutoutsAndPrecedesTheBody()
    {
        MeshInstance3D node = new();

        try
        {
            ShaderMaterial? overlay = Engine_EntityAppearance.OverlayFor(node, blended: true);

            AssertThat(overlay).IsNotNull();
            AssertThat(overlay?.RenderPriority ?? 0).IsGreater(Engine_MdlMaterial.CutoutRenderPriority);
            AssertThat(overlay?.RenderPriority ?? 0).IsLess(Engine_FadedCutouts.RaisedPriority);
            AssertThat(Engine_FadedCutouts.RaisedPriority).IsLess(0);
        }
        finally
        {
            node.Free();
        }
    }

    [TestCase]
    public void OnlyTheBodysCutoutsAreRaisedAndTheSharedMaterialIsLeftAlone()
    {
        ShaderMaterial skin = new();
        ShaderMaterial hair = new()
        {
            RenderPriority = Engine_MdlMaterial.CutoutRenderPriority,
        };
        QuadMesh quad = new();
        Godot.Collections.Array arrays = quad.GetMeshArrays();
        ArrayMesh mesh = new();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, skin);
        mesh.SurfaceSetMaterial(1, hair);
        MeshInstance3D node = new()
        {
            Mesh = mesh,
        };

        try
        {
            List<Engine_FadedCutouts.RaisedSurface> raised = Engine_FadedCutouts.CopiesFor(node);

            AssertThat(raised.Count).IsEqual(1);
            AssertThat(raised[0].Index).IsEqual(1);
            AssertThat(raised[0].Copy.RenderPriority).IsEqual(Engine_FadedCutouts.RaisedPriority);
            AssertThat(hair.RenderPriority).IsEqual(Engine_MdlMaterial.CutoutRenderPriority);
        }
        finally
        {
            node.Free();
        }
    }

    /// <summary>The classic light groups are next passes at the cutouts' priority; a glass pass at 0 stays there.</summary>
    [TestCase]
    public void TheLaterLightGroupsFollowTheirFirstPass()
    {
        ShaderMaterial glass = new() { RenderPriority = 0 };
        ShaderMaterial group = new() { RenderPriority = Engine_MdlMaterial.CutoutRenderPriority, NextPass = glass };
        ShaderMaterial hair = new() { RenderPriority = Engine_MdlMaterial.CutoutRenderPriority, NextPass = group };
        foreach (ShaderMaterial pass in new[] { glass, group, hair })
        {
            pass.Shader = new Shader { Code = "shader_type spatial;" };
        }

        ArrayMesh mesh = new();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, new QuadMesh().GetMeshArrays());
        mesh.SurfaceSetMaterial(0, hair);
        MeshInstance3D node = new() { Mesh = mesh };
        try
        {
            ShaderMaterial copy = Engine_FadedCutouts.CopiesFor(node)[0].Copy;
            var second = (ShaderMaterial)copy.NextPass;
            var third = (ShaderMaterial)second.NextPass;
            AssertThat(second.RenderPriority).IsEqual(Engine_FadedCutouts.RaisedPriority);
            AssertThat(third.RenderPriority).IsEqual(0);
            AssertThat(group.RenderPriority).IsEqual(Engine_MdlMaterial.CutoutRenderPriority);
        }
        finally
        {
            node.Free();
        }
    }

    /// <summary>A material changed while the body is faded is copied again on the next walk, and let go at rest.</summary>
    [TestCase]
    public void AChangedMaterialIsFollowedWhileFaded()
    {
        static ShaderMaterial Hair() => new() { RenderPriority = Engine_MdlMaterial.CutoutRenderPriority };
        ArrayMesh mesh = new();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, new QuadMesh().GetMeshArrays());
        mesh.SurfaceSetMaterial(0, Hair());
        MeshInstance3D node = new() { Mesh = mesh };
        try
        {
            Engine_FadedCutouts.Set(node, true);
            AssertThat(Engine_FadedCutouts.SourceOf(node, 0)).IsSame(mesh.SurfaceGetMaterial(0));
            ShaderMaterial dyed = Hair();
            node.SetSurfaceOverrideMaterial(0, dyed);
            Engine_FadedCutouts.Follow();
            AssertThat(Engine_FadedCutouts.SourceOf(node, 0)).IsSame(dyed);
            Engine_FadedCutouts.Set(node, false);
            AssertThat(Engine_FadedCutouts.SourceOf(node, 0)).IsNull();
        }
        finally
        {
            node.Free();
        }
    }
}
