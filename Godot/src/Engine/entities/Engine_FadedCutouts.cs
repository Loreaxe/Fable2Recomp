using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using Refii.Core;
using Refii.Models;

namespace Refii.Entities;

/// <summary>
/// A faded body's own cutouts (hair, two-sided cloth, trimmings) drawn after the depth the body keeps, so its
/// hidden layers do not show through it.
/// </summary>
/// <remarks>
/// The guest puts every surface of a body under 255/256 opacity, cutouts included, into the blended bucket, behind
/// all of the world's opaque draws (`sub_82219AB8` 0x82219DB0..0x82219DFC, TU1: bucket 3, item flags 0xA), and draws
/// each one depth first, with no colour, then its colour (`sub_8221BD40`, item flag 8: `sub_8221C158`). So a body's
/// hair never shows its own hidden layers. Here a cutout is drawn at
/// <see cref="Engine_MdlMaterial.CutoutRenderPriority"/>, ahead of the kept depth; while the body fades, the
/// rendering server is given copies of those materials with a later priority. The node keeps its own materials.
/// </remarks>
public static class Engine_FadedCutouts
{
    public const int RaisedPriority = Engine_MdlMaterial.FadedShellRenderPriority;

    private static readonly ConditionalWeakTable<MeshInstance3D, Raised> RaisedNodes = new();
    private static readonly List<MeshInstance3D> Stale = new();
    private static readonly List<MeshInstance3D> Gone = new();

    /// <summary>
    /// Where the kept depth is written. The Mobile renderer draws the world's cutouts with the opaque surfaces, so
    /// there it stays ahead of everything that blends, the body's own cutouts included, and nothing is raised.
    /// </summary>
    public static int DepthPriority => Engine_Platform.IsMobileRenderer
        ? (int)Material.RenderPriorityMin
        : Engine_MdlMaterial.KeptDepthRenderPriority;

    internal readonly record struct RaisedSurface(int Index, ShaderMaterial Source, ShaderMaterial Copy);

    private sealed class Raised
    {
        public required Mesh Mesh;
        public required List<RaisedSurface> Surfaces;
    }

    public static void Set(MeshInstance3D node, bool faded)
    {
        if (!RaisedNodes.TryGetValue(node, out Raised? raised))
        {
            if (faded)
                Raise(node);

            return;
        }

        if (faded && IsCurrent(node, raised))
            return;

        Lower(node, raised);

        if (faded)
            Raise(node);
    }

    /// <summary>
    /// Once a walk: a faded body whose mesh or materials were changed by someone else (the classic light groups,
    /// a bake mode, a dye) gets its copies made again.
    /// </summary>
    public static void Follow()
    {
        Stale.Clear();
        foreach ((MeshInstance3D node, Raised raised) in RaisedNodes)
        {
            if (!GodotObject.IsInstanceValid(node))
                Gone.Add(node);
            else if (!IsCurrent(node, raised))
                Stale.Add(node);
        }

        foreach (MeshInstance3D node in Gone)
            RaisedNodes.Remove(node);

        Gone.Clear();

        foreach (MeshInstance3D node in Stale)
            Refresh(node);
    }

    public static void Refresh(MeshInstance3D node)
    {
        if (RaisedNodes.TryGetValue(node, out Raised? raised))
        {
            Lower(node, raised);
            Raise(node);
        }
    }

    /// <summary>The material surface <paramref name="index"/>'s copy was made from, or null when it is not raised; for the tests.</summary>
    internal static ShaderMaterial? SourceOf(MeshInstance3D node, int index) =>
        RaisedNodes.TryGetValue(node, out Raised? raised) ? raised.Surfaces.Find(surface => surface.Index == index).Source : null;

    internal static List<RaisedSurface> CopiesFor(MeshInstance3D node)
    {
        List<RaisedSurface> surfaces = new();
        int count = node.GetSurfaceOverrideMaterialCount();

        for (int index = 0; index < count; index++)
        {
            if (node.GetActiveMaterial(index) is ShaderMaterial { RenderPriority: Engine_MdlMaterial.CutoutRenderPriority } source)
            {
                ShaderMaterial copy = Engine_MaterialCopy.Shallow(source);
                copy.RenderPriority = RaisedPriority;
                // The classic light groups are next passes of the same priority: they follow their first pass.
                for (Material? pass = copy.NextPass; pass is ShaderMaterial shaded; pass = shaded.NextPass)
                {
                    if (shaded.RenderPriority == Engine_MdlMaterial.CutoutRenderPriority)
                        shaded.RenderPriority = RaisedPriority;
                }

                surfaces.Add(new RaisedSurface(index, source, copy));
            }
        }

        return surfaces;
    }

    private static void Raise(MeshInstance3D node)
    {
        if (Engine_Platform.IsMobileRenderer || node.Mesh is not { } mesh || node.MaterialOverride is not null)
            return;

        List<RaisedSurface> surfaces = CopiesFor(node);
        Rid instance = node.GetInstance();

        foreach (RaisedSurface surface in surfaces)
        {
            Rid material = surface.Copy.GetRid();
            RenderingServer.InstanceSetSurfaceOverrideMaterial(instance, surface.Index, material);
        }

        RaisedNodes.Add(node, new Raised
        {
            Mesh = mesh,
            Surfaces = surfaces,
        });
    }

    private static void Lower(MeshInstance3D node, Raised raised)
    {
        RaisedNodes.Remove(node);
        int count = node.GetSurfaceOverrideMaterialCount();
        Rid instance = node.GetInstance();

        foreach (RaisedSurface surface in raised.Surfaces)
        {
            if (surface.Index >= count)
                continue;

            Rid material = node.GetSurfaceOverrideMaterial(surface.Index)?.GetRid() ?? default;
            RenderingServer.InstanceSetSurfaceOverrideMaterial(instance, surface.Index, material);
        }
    }

    private static bool IsCurrent(MeshInstance3D node, Raised raised)
    {
        if (!ReferenceEquals(node.Mesh, raised.Mesh))
            return false;

        foreach (RaisedSurface surface in raised.Surfaces)
        {
            if (!ReferenceEquals(node.GetActiveMaterial(surface.Index), surface.Source))
                return false;
        }

        return true;
    }
}
