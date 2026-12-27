namespace Refii.Tests.Entities;

using GdUnit4;
using Godot;
using Refii.Entities;
using Refii.Host;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>
/// Where the depth a faded body or coat keeps is written (issue #198). A cutout's colour is drawn in
/// the transparent pass, so depth written ahead of it leaves the cutout black behind the faded body.
/// </summary>
[TestSuite]
public class KeptDepthOrderTests
{
    [TestCase]
    [RequireGodotRuntime]
    public void AFadedBodysDepthComesAfterTheCutoutsAndBeforeTheRest()
    {
        var body = new MeshInstance3D();
        try
        {
            foreach (bool masked in new[] { false, true })
            {
                Engine_EntityAppearance.SaturationMaskActiveForTests = masked;
                Engine_EntityAppearance.SyncSaturationMaskState();
                uint flags = HostBridge.EntityAppearance.DrawableFlag |
                    (masked ? HostBridge.EntityAppearance.SaturationFlag : 0u);
                Engine_EntityAppearance.Apply(body, new(0.5f, 1f, 1f, Vector4.One, flags), principal: false);

                AssertThat(body.MaterialOverlay).IsNotNull();
                AssertThat(body.MaterialOverlay.RenderPriority).IsGreater(Engine_MdlMaterial.CutoutRenderPriority);
                AssertThat(body.MaterialOverlay.RenderPriority).IsLess(0);
            }
        }
        finally
        {
            Engine_EntityAppearance.Forget(body);
            Engine_EntityAppearance.SaturationMaskActiveForTests = null;
            Engine_EntityAppearance.SyncSaturationMaskState();
            body.Free();
        }
    }

    /// <summary>A faded coat's colour follows its own depth; at rest it is a cutout like any other.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public void AFadedCoatIsDrawnAfterItsOwnDepth()
    {
        ShaderMaterial[] shells = { new(), new(), new() };
        ShaderMaterial[] depth = { new(), new(), new() };
        foreach (ShaderMaterial pass in depth)
        {
            pass.RenderPriority = Engine_MdlMaterial.KeptDepthRenderPriority;
        }

        Engine_ModernFur.LinkPassChain(shells, depth, 2);
        AssertThat(shells[1].NextPass).IsSame(depth[0]);
        foreach (ShaderMaterial pass in shells)
        {
            AssertThat(pass.RenderPriority).IsGreater(Engine_MdlMaterial.KeptDepthRenderPriority);
            AssertThat(pass.RenderPriority).IsLess(0);
        }

        Engine_ModernFur.LinkPassChain(shells, null, 2);
        foreach (ShaderMaterial pass in shells)
        {
            AssertThat(pass.RenderPriority).IsEqual(Engine_MdlMaterial.CutoutRenderPriority);
        }
    }
}
