using System;
using System.Collections.Generic;
using Godot;
using Refii.Gdb;

namespace Refii.Level;

/// <summary>
/// Categories of level objects in the 3D Editor for filtering and visual gizmo overlays.
/// </summary>
public enum LevelNodeCategory : byte
{
    Prop = 0,
    CreatureOrNpc = 1,
    VillageOrNpcMarker = 2,
    CombatSpawner = 3,
    PatrolOrSpline = 4,
    TriggerOrExit = 5,
    StaticEnvironment = 6,
    AiNavGraph = 7,
}

/// <summary>
/// Centralizes reading and stamping GDB record lineage and <c>&lt;level&gt;.save</c> layer/state
/// metadata on Godot <see cref="Node"/> instances so all level builders, inspectors, and diff
/// compilers share a single contract.
/// </summary>
public static class LevelRecordMetadata
{
    public const string RecordHashMeta = "record_hash";
    public const string ParentHashMeta = "gdb_parent_hash";
    public const string EntityNameMeta = "gdb_entity_name";
    public const string LayerNameMeta = "gdb_layer_name";
    public const string LayerTagMeta = "gdb_layer_tag";
    public const string LayerLoadStateMeta = "gdb_layer_load";
    public const string SourceDbMeta = "gdb_source_db";
    public const string BaseTransformMeta = "gdb_base_transform";
    public const string BaseEntityNameMeta = "gdb_base_entity_name";
    public const string BaseLayerNameMeta = "gdb_base_layer_name";
    public const string BaseLoadStateMeta = "gdb_base_layer_load";
    public const string IsNewPlacementMeta = "gdb_is_new_placement";
    public const string NodeCategoryMeta = "gdb_node_category";
    public const string LevelGdbPathMeta = "gdb_level_path";
    public const string LevelSavePathMeta = "gdb_save_path";
    public const string LevelNameMeta = "gdb_level_name";
    public const string ScenarioNameMeta = "gdb_scenario_name";
    public const string AvailableScenariosMeta = "gdb_available_scenarios";
    public const string SpawnedRecordHashesMeta = "gdb_spawned_record_hashes";

    /// <summary>On the level root: the records the level drew only with nodes that carry no record of their
    /// own (effects). Such a node says that its record is there, and nothing else about it.</summary>
    public const string EffectOnlyRecordHashesMeta = "gdb_effect_only_record_hashes";

    /// <summary>On a record node or a layer container: an edit of it was saved, or its original was restored,
    /// since the level was built. It is compared with the game's data again on every save.</summary>
    public const string EditedSinceBuildMeta = "gdb_edited_since_build";

    /// <summary>Beside <see cref="EditedSinceBuildMeta"/>: the state the last save wrote. On the level root,
    /// <see cref="SavedIntoMeta"/> says which mod that save went into.</summary>
    public const string SavedStateMeta = "gdb_saved_state";
    public const string SavedIntoMeta = "gdb_saved_into";
    public const string IsLayerContainerMeta = "gdb_is_layer_container";
    public const string OwnerRecordHashMeta = "gdb_owner_record_hash";
    public const string SummaryTextMeta = "gdb_summary_text";
    public const string ModelPathMeta = "model_path";

    public const string SourceDbLevel = "level";
    public const string SourceDbGlobals = "globals";
    public const string SourceDbEntity = "entity";

    public static void StampRecordNode(
        Node3D node,
        uint recordHash,
        uint parentHash,
        string entityName,
        string layerName,
        string layerTag,
        GdbSaveLoadState loadState,
        string sourceDb,
        Transform3D baseRegionTransform,
        LevelNodeCategory category,
        bool isNewPlacement = false)
    {
        node.SetMeta(RecordHashMeta, (long)recordHash);
        node.SetMeta(ParentHashMeta, (long)parentHash);
        node.SetMeta(EntityNameMeta, entityName ?? string.Empty);
        node.SetMeta(LayerNameMeta, string.IsNullOrEmpty(layerName) ? "DefaultLayer" : layerName);
        node.SetMeta(LayerTagMeta, string.IsNullOrEmpty(layerTag) ? "id_5A4CBED4" : layerTag);
        node.SetMeta(LayerLoadStateMeta, loadState.ToXmlAttribute());
        node.SetMeta(SourceDbMeta, string.IsNullOrEmpty(sourceDb) ? SourceDbLevel : sourceDb);
        node.SetMeta(BaseTransformMeta, baseRegionTransform);
        node.SetMeta(BaseEntityNameMeta, entityName ?? string.Empty);
        node.SetMeta(BaseLayerNameMeta, string.IsNullOrEmpty(layerName) ? "DefaultLayer" : layerName);
        node.SetMeta(BaseLoadStateMeta, loadState.ToXmlAttribute());
        node.SetMeta(IsNewPlacementMeta, isNewPlacement);
        node.SetMeta(NodeCategoryMeta, (int)category);
    }

    public static void StampLayerContainer(
        Node3D layerNode,
        string layerName,
        string layerTag,
        GdbSaveLoadState loadState)
    {
        layerNode.SetMeta(IsLayerContainerMeta, true);
        layerNode.SetMeta(LayerNameMeta, layerName);
        layerNode.SetMeta(LayerTagMeta, layerTag);
        layerNode.SetMeta(LayerLoadStateMeta, loadState.ToXmlAttribute());
        layerNode.SetMeta(BaseLoadStateMeta, loadState.ToXmlAttribute());
    }

    /// <summary>
    /// The container of <paramref name="layerName"/> under <paramref name="layersRoot"/>, made when there is none.
    /// Props, creatures and markers each keep containers of their own, so a layer that one of them has not used
    /// yet gets a new one here. It takes tag and load state from a container the layer has elsewhere in
    /// <paramref name="levelRoot"/>, or else from <paramref name="levelSave"/>, the layer map the level was
    /// built with. Only a layer new to both is <c>AlwaysOn</c>.
    /// </summary>
    public static Node3D GetOrCreateLayerContainer(
        Node3D layersRoot,
        Node? levelRoot,
        string layerName,
        GdbSaveDocument? levelSave,
        Node? owner)
    {
        string safeName = layerName.Replace('/', '_').Replace('\\', '_').Replace(':', '_');
        foreach (Node child in layersRoot.GetChildren())
        {
            if (child is Node3D held && IsLayerContainer(held) && held.HasMeta(LayerNameMeta) &&
                string.Equals(held.GetMeta(LayerNameMeta).AsString(), layerName, StringComparison.OrdinalIgnoreCase))
            {
                return held;
            }
        }

        if (layersRoot.GetNodeOrNull<Node3D>(safeName) is { } named)
        {
            return named;
        }

        var container = new Node3D { Name = safeName };
        string derivedTag = layerName.Equals("DefaultLayer", StringComparison.OrdinalIgnoreCase)
            ? "id_5A4CBED4"
            : $"id_{Refii.Core.Engine_GameHash.Fnv1(layerName):X8}";
        if (FindLayerContainer(levelRoot, layerName) is { } elsewhere)
        {
            string tag = elsewhere.HasMeta(LayerTagMeta) ? elsewhere.GetMeta(LayerTagMeta).AsString() : string.Empty;
            StampLayerContainer(container, layerName, tag.Length != 0 ? tag : derivedTag, GetLoadState(elsewhere));
            // What the user changed on the layer since the level was built holds for this part of it too.
            foreach (string meta in new[] { BaseLoadStateMeta, EditedSinceBuildMeta, SavedStateMeta })
            {
                if (elsewhere.HasMeta(meta))
                {
                    container.SetMeta(meta, elsewhere.GetMeta(meta));
                }
            }
        }
        else if (levelSave?.FindLayer(layerName) is { } stated)
        {
            StampLayerContainer(
                container, layerName, string.IsNullOrWhiteSpace(stated.LayerTag) ? derivedTag : stated.LayerTag, stated.LoadState);
        }
        else
        {
            StampLayerContainer(container, layerName, derivedTag, GdbSaveLoadState.AlwaysOn);
        }

        layersRoot.AddChild(container);
        if (owner is not null)
        {
            container.Owner = owner;
        }

        return container;
    }

    /// <summary>The first container of a layer anywhere under <paramref name="root"/>, in tree order.</summary>
    public static Node3D? FindLayerContainer(Node? root, string layerName)
    {
        if (root is null)
        {
            return null;
        }

        if (root is Node3D node && IsLayerContainer(node) && node.HasMeta(LayerNameMeta) &&
            string.Equals(node.GetMeta(LayerNameMeta).AsString(), layerName, StringComparison.OrdinalIgnoreCase))
        {
            return node;
        }

        int count = root.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            if (FindLayerContainer(root.GetChild(i), layerName) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    public static bool IsLayerContainer(Node? node) =>
        node is not null &&
        node.HasMeta(IsLayerContainerMeta) &&
        node.GetMeta(IsLayerContainerMeta).AsBool();

    public static uint GetRecordHash(Node? node)
    {
        if (node is null || !node.HasMeta(RecordHashMeta))
        {
            return 0u;
        }

        return unchecked((uint)node.GetMeta(RecordHashMeta).AsInt64());
    }

    public static uint GetParentHash(Node? node)
    {
        if (node is null || !node.HasMeta(ParentHashMeta))
        {
            return 0u;
        }

        return unchecked((uint)node.GetMeta(ParentHashMeta).AsInt64());
    }

    public static string GetEntityName(Node? node) =>
        node is not null && node.HasMeta(EntityNameMeta)
            ? node.GetMeta(EntityNameMeta).AsString()
            : string.Empty;

    public static string GetLayerName(Node? node)
    {
        if (node is null)
        {
            return "DefaultLayer";
        }

        if (node.HasMeta(LayerNameMeta))
        {
            string val = node.GetMeta(LayerNameMeta).AsString();
            if (!string.IsNullOrEmpty(val))
            {
                return val;
            }
        }

        // Walk up to check if parented under a Layer container node:
        Node? current = node.GetParent();
        while (current is not null)
        {
            if (IsLayerContainer(current) && current.HasMeta(LayerNameMeta))
            {
                return current.GetMeta(LayerNameMeta).AsString();
            }

            current = current.GetParent();
        }

        return "DefaultLayer";
    }

    public static GdbSaveLoadState GetLoadState(Node? node)
    {
        if (node is null)
        {
            return GdbSaveLoadState.AlwaysOn;
        }

        if (node.HasMeta(LayerLoadStateMeta))
        {
            return GdbSaveLoadStateExtensions.ParseLoadState(
                node.GetMeta(LayerLoadStateMeta).AsString());
        }

        Node? current = node.GetParent();
        while (current is not null)
        {
            if (IsLayerContainer(current) && current.HasMeta(LayerLoadStateMeta))
            {
                return GdbSaveLoadStateExtensions.ParseLoadState(
                    current.GetMeta(LayerLoadStateMeta).AsString());
            }

            current = current.GetParent();
        }

        return GdbSaveLoadState.AlwaysOn;
    }

    public static bool TryGetBaseTransform(Node? node, out Transform3D baseTransform)
    {
        if (node is not null && node.HasMeta(BaseTransformMeta))
        {
            Variant v = node.GetMeta(BaseTransformMeta);
            if (v.VariantType == Variant.Type.Transform3D)
            {
                baseTransform = v.AsTransform3D();
                return true;
            }
        }

        baseTransform = Transform3D.Identity;
        return false;
    }

    /// <summary>
    /// Walks up from a clicked child mesh (e.g. GMD door/window, companion mesh, or secondary mesh)
    /// to find the owning 1:1 GDB record node.
    /// </summary>
    public static Node3D? FindOwningRecordNode(Node? startNode)
    {
        Node? current = startNode;
        while (current is not null)
        {
            if (current is Node3D n3d && GetRecordHash(n3d) != 0)
            {
                return n3d;
            }

            current = current.GetParent();
        }

        return null;
    }

    /// <summary>
    /// Walks up from any node inside a level scene to find the root <c>LevelScene</c> node
    /// carrying <see cref="LevelGdbPathMeta"/>.
    /// </summary>
    public static Node3D? FindLevelRootNode(Node? startNode)
    {
        Node? current = startNode;
        while (current is not null)
        {
            if (current is Node3D n3d && n3d.HasMeta(LevelGdbPathMeta))
            {
                return n3d;
            }

            current = current.GetParent();
        }

        return null;
    }

    /// <summary>
    /// Computes a node's transform relative to the level root so parenting under <c>Layers/&lt;LayerName&gt;</c>
    /// or user organizational folders never alters its region-space coordinates.
    /// </summary>
    public static Transform3D ComputeRegionTransform(Node3D node, Node3D? levelRoot = null)
    {
        levelRoot ??= FindLevelRootNode(node);
        if (levelRoot is null || ReferenceEquals(node, levelRoot))
        {
            return node.Transform;
        }

        Transform3D accum = node.Transform;
        Node? current = node.GetParent();
        while (current is not null && !ReferenceEquals(current, levelRoot))
        {
            if (current is Node3D parent3D)
            {
                accum = parent3D.Transform * accum;
            }

            current = current.GetParent();
        }

        return accum;
    }

    /// <summary>
    /// Sets a node's local transform so its region-space transform relative to <paramref name="levelRoot"/>
    /// matches <paramref name="desiredRegionTransform"/>.
    /// </summary>
    public static void ApplyRegionTransform(Node3D node, Transform3D desiredRegionTransform, Node3D? levelRoot = null)
    {
        levelRoot ??= FindLevelRootNode(node);
        if (levelRoot is null || ReferenceEquals(node, levelRoot))
        {
            node.Transform = desiredRegionTransform;
            return;
        }

        Node? parent = node.GetParent();
        if (parent is Node3D parent3D && !ReferenceEquals(parent3D, levelRoot))
        {
            Transform3D parentRegion = ComputeRegionTransform(parent3D, levelRoot);
            node.Transform = parentRegion.AffineInverse() * desiredRegionTransform;
        }
        else
        {
            node.Transform = desiredRegionTransform;
        }
    }

    /// <summary>
    /// Whether the node was built or placed AS its record (<see cref="StampRecordNode"/>). An attached
    /// effect carries its record's hash too, but its name, layer and place are its own.
    /// </summary>
    public static bool SpeaksForRecord(Node? node) =>
        GetRecordHash(node) != 0u && node!.HasMeta(EntityNameMeta);

    public static HashSet<uint> ReadHashes(Node node, string meta)
    {
        var hashes = new HashSet<uint>();
        if (node.HasMeta(meta))
        {
            foreach (long raw in node.GetMeta(meta).AsInt64Array())
            {
                uint hash = unchecked((uint)raw);
                if (hash != 0u)
                {
                    hashes.Add(hash);
                }
            }
        }

        return hashes;
    }

    public static void WriteHashes(Node node, string meta, IReadOnlyCollection<uint> hashes)
    {
        var raw = new long[hashes.Count];
        int at = 0;
        foreach (uint hash in hashes)
        {
            raw[at++] = hash;
        }

        node.SetMeta(meta, raw);
    }

    /// <summary>
    /// The records the scene still holds: those with a node of their own, and those an effect alone drew
    /// when the level was built and still draws. A deleted prop's leftover effect does not keep it.
    /// </summary>
    public static HashSet<uint> CollectPresentRecordHashes(Node3D levelRoot, bool includeCulled = false, bool effects = true)
    {
        var present = new HashSet<uint>();
        var drawnByEffect = new HashSet<uint>();
        CollectPresent(levelRoot, present, drawnByEffect, includeCulled);
        if (!effects)
        {
            return present;
        }

        if (levelRoot.HasMeta(EffectOnlyRecordHashesMeta))
        {
            drawnByEffect.IntersectWith(ReadHashes(levelRoot, EffectOnlyRecordHashesMeta));
        }

        present.UnionWith(drawnByEffect);
        return present;
    }

    private static void CollectPresent(Node node, HashSet<uint> present, HashSet<uint> drawnByEffect, bool includeCulled)
    {
        uint hash = GetRecordHash(node);
        if (hash != 0u)
        {
            if (!SpeaksForRecord(node))
            {
                drawnByEffect.Add(hash);
            }
            else if (includeCulled || !IsAbyssCulled(node))
            {
                present.Add(hash);
            }
        }

        int count = node.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            CollectPresent(node.GetChild(i), present, drawnByEffect, includeCulled);
        }
    }

    public static bool IsRecordNode(Node? node) =>
        GetRecordHash(node) != 0u;

    public static bool IsRecordNode(Node? node, out uint recordHash)
    {
        recordHash = GetRecordHash(node);
        return recordHash != 0u;
    }

    /// <summary>
    /// Checks whether the given transform represents an abyss-culled (logically deleted) record,
    /// having been placed deep underground (Z or Y &lt;= -9000) or scaled to zero by a .tu deletion override.
    /// </summary>
    public static bool IsAbyssCulled(Transform3D transform)
    {
        if (transform.Origin.Y <= -9000f || transform.Origin.Z <= -9000f)
        {
            return true;
        }
        // The game places objects as small as a hundredth of their size (the castle's map pieces): only
        // a scale of nothing, which GdbTransformMath.BuildTransform never makes, is a deletion.
        float det = MathF.Abs(transform.Basis.Determinant());
        if (det <= 1e-12f)
        {
            return true;
        }
        return false;
    }

    /// <summary>
    /// Checks whether the given node represents an abyss-culled (logically deleted) record,
    /// having been placed deep underground (Z or Y &lt;= -9000) or scaled to zero by a .tu deletion override.
    /// </summary>
    public static bool IsAbyssCulled(Node? node)
    {
        if (node is Node3D n3d)
        {
            return IsAbyssCulled(n3d.Transform);
        }
        return false;
    }

    public static void CollectRecordHashes(Node? root, ISet<uint> into, bool includeCulled = false)
    {
        if (root is null)
        {
            return;
        }

        uint hash = GetRecordHash(root);
        if (hash != 0u && (includeCulled || !IsAbyssCulled(root)))
        {
            into.Add(hash);
        }

        int count = root.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            CollectRecordHashes(root.GetChild(i), into, includeCulled);
        }
    }

    /// <summary>
    /// Searches <paramref name="node"/> and its direct children for a stamped model path metadata.
    /// </summary>
    public static string FindModelPath(Node? node)
    {
        if (node is null)
        {
            return string.Empty;
        }

        if (node.HasMeta(ModelPathMeta))
        {
            string p = node.GetMeta(ModelPathMeta).AsString();
            if (!string.IsNullOrEmpty(p))
            {
                return p;
            }
        }

        if (node is MeshInstance3D mesh && Refii.Models.Engine_BnkMeshLoader.Recognises(mesh.Mesh?.ResourcePath ?? string.Empty))
            return mesh.Mesh!.ResourcePath[Refii.Models.Engine_BnkMeshLoader.PathPrefix.Length..];

        int count = node.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            Node child = node.GetChild(i);
            if (child.HasMeta(ModelPathMeta))
            {
                string p = child.GetMeta(ModelPathMeta).AsString();
                if (!string.IsNullOrEmpty(p))
                {
                    return p;
                }
            }
            if (child is MeshInstance3D childMesh && Refii.Models.Engine_BnkMeshLoader.Recognises(childMesh.Mesh?.ResourcePath ?? string.Empty))
                return childMesh.Mesh!.ResourcePath[Refii.Models.Engine_BnkMeshLoader.PathPrefix.Length..];
        }

        return string.Empty;
    }
}
