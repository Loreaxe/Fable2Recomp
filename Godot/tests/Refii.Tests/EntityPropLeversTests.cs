using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Godot;
using Refii.Core;
using Refii.Entities;
using Refii.Launcher.Core;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// The rigid entity props' levers (Engine_EntityPropLevers): `android_entity_batches`,
/// `android_entity_batch_cell_metres`, `android_entity_prop_lod_bias`, `android_entity_prop_distance_scale`,
/// and the shared range rule's reach scale they ride on.
/// </summary>
[TestSuite]
public sealed class EntityPropLeversTests
{
    private static string FileText(string repoPath, [System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
        System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(source)!, "../../..", repoPath))).Replace("\r\n", "\n");

    private static Dictionary<string, string> With(string key, string value) => new() { [key] = value };

    /// <summary>Entity batching is permanently retired under P4A Host VFS ownership.</summary>
    [TestCase]
    public void EntityBatchingRetiresUnderP4A()
    {
        AssertThat(Engine_EntityPropLevers.Mode(new Dictionary<string, string>())).IsEqual(Engine_EntityPropLevers.Auto);
        (bool enabled, _, int minInstances) = Engine_EntityPropLevers.Batching(
            Engine_EntityPropLevers.Auto, leanModern: false, cellMetres: 16f,
            occlusionEnabled: true, forwardPlus: true, retiredByP4A: true);
        AssertThat(enabled).IsFalse();
        AssertThat(minInstances).IsEqual(1);
    }

    /// <summary>The bias is held to 0.1..4 and the distance to 0.25..4, 1 unless set.</summary>
    [TestCase]
    public void ValuesAreClamped()
    {
        AssertThat(Engine_EntityPropLevers.WantedCell(new Dictionary<string, string>())).IsEqual(24f);
        AssertThat(Engine_EntityPropLevers.WantedBias(new Dictionary<string, string>())).IsEqual(1f);
        AssertThat(Engine_EntityPropLevers.WantedBias(With(Engine_EntityPropLevers.LodBiasKey, "0.5"))).IsEqual(0.5f);
        AssertThat(Engine_EntityPropLevers.WantedBias(With(Engine_EntityPropLevers.LodBiasKey, "0"))).IsEqual(1f);
        AssertThat(Engine_EntityPropLevers.WantedBias(With(Engine_EntityPropLevers.LodBiasKey, "9"))).IsEqual(4f);
        AssertThat(Engine_EntityPropLevers.WantedDistance(new Dictionary<string, string>())).IsEqual(1f);
        AssertThat(Engine_EntityPropLevers.WantedDistance(With(Engine_EntityPropLevers.DistanceKey, "0.75"))).IsEqual(0.75f);
        AssertThat(Engine_EntityPropLevers.WantedDistance(With(Engine_EntityPropLevers.DistanceKey, "0.1"))).IsEqual(0.25f);
        AssertThat(Engine_EntityPropLevers.WantedDistance(With(Engine_EntityPropLevers.DistanceKey, "5"))).IsEqual(4f);
    }

    /// <summary>With defaults both prop levers are neutral.</summary>
    [TestCase]
    public void TheDesktopKeepsTheSharedRule()
    {
        AssertThat(Engine_EntityPropLevers.LodBias).IsEqual(1f);
        AssertThat(Engine_EntityPropLevers.DistanceScale).IsEqual(1f);
        AssertThat(Engine_EntityPropLevers.MaxCellMetres).IsEqual(Refii.Level.Engine_LevelProps.BatchCellMetres * 2f);
    }

    /// <summary>The reach scale multiplies a stated range and its margin; 1 leaves the shared rule exactly as it was.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public void ReachScaleMultipliesTheStatedRange()
    {
        var mesh = new BoxMesh { Size = new Vector3(3f, 3f, 3f) };
        var node = new MeshInstance3D { Mesh = mesh };
        try
        {
            node.SetMeta(Refii.Level.Engine_PropDrawRange.Meta, new[] { 0f, 0f, 40f, 4f, 1f });
            Refii.Level.Engine_PropStreamer.ApplyVisibilityRange(node, mesh);
            float end = node.VisibilityRangeEnd, margin = node.VisibilityRangeEndMargin;
            Refii.Level.Engine_PropStreamer.ApplyVisibilityRange(node, mesh, 1f);
            AssertThat(node.VisibilityRangeEnd).IsEqual(end);
            AssertThat(node.VisibilityRangeEndMargin).IsEqual(margin);
            Refii.Level.Engine_PropStreamer.ApplyVisibilityRange(node, mesh, 0.5f);
            AssertThat(node.VisibilityRangeEnd).IsEqual(end * 0.5f);
            AssertThat(node.VisibilityRangeEndMargin).IsEqual(margin * 0.5f);
            // Read again from the stamp, never compounded.
            Refii.Level.Engine_PropStreamer.ApplyVisibilityRange(node, mesh, 0.5f);
            AssertThat(node.VisibilityRangeEnd).IsEqual(end * 0.5f);
        }
        finally
        {
            node.Free();
        }
    }

    /// <summary>A small prop's size tier moves with the scale too.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public void ReachScaleMultipliesTheSizeTier()
    {
        var mesh = new BoxMesh { Size = new Vector3(0.4f, 0.4f, 0.4f) };
        var node = new MeshInstance3D { Mesh = mesh };
        try
        {
            Refii.Level.Engine_PropStreamer.ApplyVisibilityRange(node, mesh);
            float end = node.VisibilityRangeEnd;
            if (end <= 0f)
            {
                return; // prop_cull_distance_scale 0 in this configuration: no tier to scale.
            }

            Refii.Level.Engine_PropStreamer.ApplyVisibilityRange(node, mesh, 0.5f);
            AssertThat(node.VisibilityRangeEnd).IsEqualApprox(end * 0.5f, 1e-4f);
        }
        finally
        {
            node.Free();
        }
    }

    /// <summary>A cell adds at most 24 m to its draw distance, a region-wide batch its whole half diagonal.</summary>
    [TestCase]
    public void RangeSpreadIsCappedForACellOnly()
    {
        AssertThat(Refii.Level.Engine_PropStreamer.RangeSpread(10f, false)).IsEqual(10f);
        AssertThat(Refii.Level.Engine_PropStreamer.RangeSpread(300f, false)).IsEqual(24f);
        AssertThat(Refii.Level.Engine_PropStreamer.RangeSpread(300f, true)).IsEqual(300f);
        AssertThat(Refii.Level.Engine_PropStreamer.RangeSpread(-1f, true)).IsEqual(0f);
        AssertThat(Refii.Level.Engine_PropStreamer.RangeSpread(float.NaN, true)).IsEqual(0f);
    }

    /// <summary>
    /// Plants put back from GPU culling for ray tracing: one batch spans the region, so it is in reach from every
    /// plant in it, and asking for the ranges again (a live setting change) keeps that.
    /// </summary>
    [TestCase]
    [RequireGodotRuntime]
    public void ARegionWideBatchReachesItsFarthestPlant()
    {
        var mesh = new BoxMesh { Size = new Vector3(0.4f, 0.4f, 0.4f) };
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = 2 };
        multi.SetInstanceTransform(0, new Transform3D(Basis.Identity, new Vector3(-300f, 0f, 0f)));
        multi.SetInstanceTransform(1, new Transform3D(Basis.Identity, new Vector3(300f, 0f, 0f)));
        var node = new MultiMeshInstance3D { Multimesh = multi };
        try
        {
            node.SetMeta(Refii.Level.Engine_PropStreamer.BatchSpreadMeta, 300f);
            Refii.Level.Engine_PropStreamer.ApplyVisibilityRange(node, mesh);
            float cell = node.VisibilityRangeEnd;
            if (cell <= 0f)
            {
                return; // prop_cull_distance_scale 0 in this configuration: nothing is cut.
            }

            AssertThat(cell).IsLess(300f);
            node.SetMeta(Refii.Level.Engine_PropStreamer.RegionWideMeta, true);
            for (int pass = 0; pass < 2; pass++)
            {
                Refii.Level.Engine_PropStreamer.ApplyVisibilityRange(node, mesh);
                AssertThat(node.VisibilityRangeEnd).IsEqualApprox(cell - 24f + 300f, 1e-3f);
            }
        }
        finally
        {
            node.Free();
        }
    }

    /// <summary>Every key is registered with its default and has a player's name.</summary>
    [TestCase]
    public void EveryKeyIsRegisteredWithItsDefaultAndAPlayersName()
    {
        var expected = new Dictionary<string, string>
        {
            [Engine_EntityPropLevers.LodBiasKey] = "1",
            [Engine_EntityPropLevers.DistanceKey] = "1",
        };
        foreach ((string key, string value) in expected)
        {
            RuntimeCVarDefinition? row = RuntimeCVarSet.All.SingleOrDefault(d => d.Name == key);
            AssertThat(row).OverrideFailureMessage(key).IsNotNull();
            AssertThat(row!.DefaultValue).OverrideFailureMessage(key).IsEqual(value);
            AssertThat(SettingMetadata.HasExplicit(key)).OverrideFailureMessage(key).IsTrue();
        }
    }

    /// <summary>
    /// The hooks: GameWindow ticks Engine_EntityPropLevers, and GameEntities applies range levers
    /// while interior submeshes keep the shared streamer range.
    /// </summary>
    [TestCase]
    public void TheHooksAreInPlace()
    {
        string window = FileText("Godot/src/game/GameWindow.cs");
        AssertThat(window).Contains("Refii.Entities.Engine_EntityPropLevers.Tick();");

        string feed = RepoSourceHelper.ReadGodotPartials("src/game", "GameEntities");
        AssertThat(feed).NotContains("Refii.Level.Engine_PropStreamer.ApplyVisibilityRange(node,");
        AssertThat(feed).Contains("Refii.Level.Engine_PropStreamer.ApplyVisibilityRange(intNode, intMesh);");
    }
}
