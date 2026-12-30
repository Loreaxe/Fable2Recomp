using System;
using System.Collections.Generic;
using Godot;

namespace Refii.Models;

/// <summary>
/// What the classic renderer keeps about a region's nodes while the region is parked (Fable 3's
/// Sanctuary and the world it is opened from).
/// </summary>
/// <remarks>
/// The light groups, the sun casters, the mist of the background patches and the far trees each
/// drop a node that leaves the tree, and a node is given to them once, when it streams in. A region
/// put back whole streams nothing: without this it stood with the light group's materials on a
/// constant row that meanwhile served something else, flat white, and cast no shadow.
/// </remarks>
public static class Engine_ClassicPark
{
    private sealed record Snapshot(
        object LitInstances,
        List<GeometryInstance3D> Casters,
        List<(MeshInstance3D Node, ShaderMaterial? Page)> Mist,
        List<(GeometryInstance3D Node, Mesh Mesh)> Trees);

    /// <summary>
    /// The nodes under <paramref name="region"/>, each back on the materials and the constant row it
    /// had before any light or mist met it. Before the region leaves the tree; null when not classic.
    /// </summary>
    public static object? Take(Node region) => Engine_ClassicMaterial.Active
        ? new Snapshot(
            Engine_ClassicLitInstances.Park(region),
            Engine_ClassicCasters.StandingUnder(region),
            Refii.Level.Engine_ClassicVistaMist.Park(region),
            Engine_ClassicBillboards.StandingUnder(region))
        : null;

    /// <summary>Gives the nodes back to their keepers. After the region is in the tree again.</summary>
    public static void Restore(object? taken)
    {
        if (taken is not Snapshot snapshot)
        {
            return;
        }
        Engine_ClassicLitInstances.Restore(snapshot.LitInstances);
        foreach (GeometryInstance3D node in snapshot.Casters)
        {
            Engine_ClassicCasters.Register(node);
        }
        foreach ((MeshInstance3D node, ShaderMaterial? page) in snapshot.Mist)
        {
            if (GodotObject.IsInstanceValid(node))
            {
                Refii.Level.Engine_ClassicVistaMist.Track(node, page);
            }
        }
        foreach ((GeometryInstance3D node, Mesh mesh) in snapshot.Trees)
        {
            if (GodotObject.IsInstanceValid(node))
            {
                Engine_ClassicBillboards.Register(node, mesh);
            }
        }
    }
}
