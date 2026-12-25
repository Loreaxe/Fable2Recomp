using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Refii.Core;
using Refii.Gdb;
using Refii.Mods;
using Refii.Host;

namespace Refii.Level;

/// <summary>
/// Pure-C# snapshot of a 1:1 GDB record node in a 3D level scene, decoupled from <see cref="Node3D"/>
/// so <see cref="LevelGdbPatchCompiler"/> can be unit-tested in headless CLI without unmanaged Godot objects.
/// </summary>
public sealed class LevelSceneRecordSnapshot
{
    public uint RecordHash { get; init; }
    public uint ParentHash { get; init; }
    public string EntityName { get; init; } = string.Empty;
    public string LayerName { get; init; } = "DefaultLayer";
    public string LayerTag { get; init; } = "id_5A4CBED4";
    public GdbSaveLoadState LoadState { get; init; } = GdbSaveLoadState.AlwaysOn;
    public string SourceDb { get; init; } = string.Empty;
    public string ModelPath { get; init; } = string.Empty;
    public Transform3D CurrentRegionTransform { get; init; } = Transform3D.Identity;
    public Transform3D BaseRegionTransform { get; init; } = Transform3D.Identity;
    public LevelNodeCategory Category { get; init; } = LevelNodeCategory.Prop;
    public bool HasBaseTransform { get; init; } = false;
    public bool IsNewPlacement { get; set; }

    /// <summary>Name, layer and load state the level was built with; null when the node does not say, and
    /// then the base <c>.save</c> is compared.</summary>
    public string? BaseEntityName { get; init; }
    public string? BaseLayerName { get; init; }
    public GdbSaveLoadState? BaseLoadState { get; init; }

    /// <summary>See <see cref="LevelRecordMetadata.EditedSinceBuildMeta"/>.</summary>
    public bool EditedSinceBuild { get; init; }
}

/// <summary>
/// Pure-C# snapshot of a <c>.save</c> layer container in a 3D level scene.
/// </summary>
public sealed class LevelSceneLayerSnapshot
{
    public string LayerName { get; init; } = string.Empty;
    public string LayerTag { get; init; } = string.Empty;
    public GdbSaveLoadState LoadState { get; init; } = GdbSaveLoadState.AlwaysOn;

    /// <summary>The state the level was built with; null when the container does not say.</summary>
    public GdbSaveLoadState? BaseLoadState { get; init; }

    /// <summary>See <see cref="LevelRecordMetadata.EditedSinceBuildMeta"/>.</summary>
    public bool EditedSinceBuild { get; init; }
}

/// <summary>
/// Result of compiling a 3D <c>LevelScene</c>'s edits into sparse <c>&lt;level&gt;.gdb.tu</c>,
/// optional <c>globals/globals.gdb.tu</c>, and <c>&lt;level&gt;.save.tu</c> patches.
/// </summary>
public sealed class LevelPatchCompileResult
{
    public string LevelGdbSubPath { get; set; } = string.Empty;
    public string LevelGdbTuSubPath => string.IsNullOrEmpty(LevelGdbSubPath) ? string.Empty : LevelGdbSubPath + ".tu";
    public string LevelSaveSubPath { get; set; } = string.Empty;
    public string LevelSaveTuSubPath => string.IsNullOrEmpty(LevelSaveSubPath) ? string.Empty : LevelSaveSubPath + ".tu";
    public GdbPatchDatabase LevelGdbPatch { get; set; } = new();
    public GdbPatchDatabase GlobalsGdbPatch { get; set; } = new();
    public SaveMapPatch SavePatch { get; set; } = new();

    public int ModifiedTransformCount { get; set; }
    public int NewPlacementCount { get; set; }
    public int DeletedRecordCount { get; set; }
    public int LayerMoveCount { get; set; }
    public int RenameCount { get; set; }

    /// <summary>Edits of the mod taken back because the object stands where the game has it again.</summary>
    public int RevertedCount { get; set; }

    /// <summary>Entities the mod's <c>.save.tu</c> names after an effect node: what saves of an earlier
    /// version wrote over the real names. Reported, never changed.</summary>
    public int EffectNamedEntityCount { get; set; }

    /// <summary>What the user should know about this save beside its counts, a sentence each.</summary>
    public List<string> Notes { get; } = new();

    /// <summary>The mod already held exactly this, so its file was not written.</summary>
    public bool NothingToSave { get; set; }

    /// <summary>Why the game will not load this level's changes although they are saved; empty when it will.
    /// See <see cref="LevelGdbPatchCompiler.CheckLevelCombines"/>.</summary>
    public string CombineError { get; set; } = string.Empty;

    /// <summary>Records and layers this save looked at because the user edited them.</summary>
    public HashSet<uint> EditedRecords { get; } = new();
    public HashSet<string> EditedLayers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int LayerStateOverrideCount { get; set; }

    /// <summary>The counts for a message to the user; what did not happen is left out, but for the first three.</summary>
    public string Describe() =>
        $"{ModifiedTransformCount} moved, {NewPlacementCount} added, {DeletedRecordCount} removed" +
        (RenameCount > 0 ? $", {RenameCount} renamed" : string.Empty) +
        (LayerMoveCount > 0 ? $", {LayerMoveCount} moved to another layer" : string.Empty) +
        (LayerStateOverrideCount > 0 ? $", {LayerStateOverrideCount} layer state(s)" : string.Empty) +
        (RevertedCount > 0 ? $", {RevertedCount} back to the original" : string.Empty);

    public bool HasAnyChanges =>
        ModifiedTransformCount > 0 ||
        NewPlacementCount > 0 ||
        DeletedRecordCount > 0 ||
        LayerMoveCount > 0 ||
        RenameCount > 0 ||
        RevertedCount > 0 ||
        LayerStateOverrideCount > 0 ||
        LevelGdbPatch.Entries.Count > 0 ||
        !SavePatch.IsEmpty;
}

/// <summary>What a mod package holds for one level; null where it has no such file.</summary>
public sealed class LevelModPatches
{
    public GdbPatchDatabase? Level { get; init; }
    public GdbPatchDatabase? Globals { get; init; }
    public SaveMapPatch? Save { get; init; }
}

/// <summary>
/// Compiles 3D viewport level edits (transform changes, new placements, deletions, and <c>.save</c> layer
/// or load-state changes) into sparse <c>&lt;level&gt;.gdb.tu</c> and <c>&lt;level&gt;.save.tu</c> overlays
/// with zero false diffs from editor hierarchy grouping.
/// </summary>
public static class LevelGdbPatchCompiler
{
    public const uint HashScale = 0xEC462524;

    private static readonly uint[] TransformComponentFieldHashes =
    {
        GdbHash.TransformComponent,
        GdbHash.SimpleTransformComponent,
        GdbHash.PhysicsSimulationKeyframedComponent,
        GdbHash.PhysicsSimulationStaticComponent,
        GdbHash.PhysicsSimulationDynamicComponent,
        0xFB32DB6F, // PhysicsSimulationCharacterNavigatorComponent
        0x05BD8E7B, // PhysicsSimpleComponent
    };

    /// <summary>
    /// Scans an edited <paramref name="levelRoot"/> scene tree, compares all 1:1 record nodes against
    /// their baseline transforms and vanilla <c>.save</c> layer assignments, and produces sparse
    /// <c>.gdb.tu</c> and <c>.save.tu</c> patches.
    /// </summary>
    public static LevelPatchCompileResult Compile(
        Node3D levelRoot,
        GdbView? baseLevelView,
        GdbSaveDocument? baseSaveDoc,
        GdbMulti? supplementalMulti = null,
        GdbPatchDatabase? existingLevelPatch = null,
        GdbPatchDatabase? existingGlobalsPatch = null,
        SaveMapPatch? existingSavePatch = null)
    {
        if (levelRoot is null)
        {
            throw new ArgumentNullException(nameof(levelRoot));
        }

        string gdbSubPath = levelRoot.HasMeta(LevelRecordMetadata.LevelGdbPathMeta)
            ? levelRoot.GetMeta(LevelRecordMetadata.LevelGdbPathMeta).AsString()
            : string.Empty;
        string saveSubPath = levelRoot.HasMeta(LevelRecordMetadata.LevelSavePathMeta)
            ? levelRoot.GetMeta(LevelRecordMetadata.LevelSavePathMeta).AsString()
            : Engine_LevelGdb.SiblingWithExtension(gdbSubPath, ".save");

        TakeSceneSnapshot(
            levelRoot,
            baseSaveDoc,
            out List<LevelSceneRecordSnapshot> recordSnapshots,
            out List<LevelSceneLayerSnapshot> layerSnapshots,
            out HashSet<uint> baselineSpawned);

        return CompileSnapshots(
            gdbSubPath,
            saveSubPath,
            recordSnapshots,
            layerSnapshots,
            baselineSpawned,
            baseLevelView,
            baseSaveDoc,
            supplementalMulti,
            existingLevelPatch,
            existingGlobalsPatch,
            existingSavePatch,
            LevelRecordMetadata.CollectPresentRecordHashes(levelRoot));
    }

    /// <summary>
    /// Traverses <paramref name="levelRoot"/> to capture pure snapshots of all record nodes,
    /// layer containers, and baseline spawned hashes.
    /// </summary>
    public static void TakeSceneSnapshot(
        Node3D levelRoot,
        GdbSaveDocument? baseSaveDoc,
        out List<LevelSceneRecordSnapshot> recordSnapshots,
        out List<LevelSceneLayerSnapshot> layerSnapshots,
        out HashSet<uint> baselineSpawned)
    {
        baseSaveDoc ??= new GdbSaveDocument();

        var liveNodesByHash = new Dictionary<uint, Node3D>();
        var layerContainers = new Dictionary<string, Node3D>(StringComparer.OrdinalIgnoreCase);
        CollectSceneNodesRecursive(levelRoot, liveNodesByHash, layerContainers, baseSaveDoc);

        layerSnapshots = new List<LevelSceneLayerSnapshot>(layerContainers.Count);
        foreach (var (layerName, containerNode) in layerContainers)
        {
            string rawState = containerNode.HasMeta(LevelRecordMetadata.LayerLoadStateMeta)
                ? containerNode.GetMeta(LevelRecordMetadata.LayerLoadStateMeta).AsString()
                : string.Empty;
            string layerTag = containerNode.HasMeta(LevelRecordMetadata.LayerTagMeta)
                ? containerNode.GetMeta(LevelRecordMetadata.LayerTagMeta).AsString()
                : string.Empty;
            GdbSaveLoadState state = GdbSaveLoadStateExtensions.ParseLoadState(rawState);
            if (state != GdbSaveLoadState.Unknown)
            {
                layerSnapshots.Add(new LevelSceneLayerSnapshot
                {
                    LayerName = layerName,
                    LayerTag = layerTag,
                    LoadState = state,
                    BaseLoadState = BuiltLoadState(containerNode),
                    EditedSinceBuild = containerNode.HasMeta(LevelRecordMetadata.EditedSinceBuildMeta),
                });
            }
        }

        recordSnapshots = new List<LevelSceneRecordSnapshot>(liveNodesByHash.Count);
        foreach (var (recordHash, node3D) in liveNodesByHash)
        {
            ResolveEffectiveNodeLayerAndState(
                node3D,
                baseSaveDoc,
                out string effectiveLayerName,
                out string effectiveLayerTag,
                out GdbSaveLoadState effectiveLoadState);

            string entityName = LevelRecordMetadata.GetEntityName(node3D);
            string? baseEntityName = node3D.HasMeta(LevelRecordMetadata.BaseEntityNameMeta)
                ? node3D.GetMeta(LevelRecordMetadata.BaseEntityNameMeta).AsString()
                : null;
            bool keepsName = string.Equals(entityName, baseEntityName, StringComparison.Ordinal);
            if (string.IsNullOrWhiteSpace(entityName))
            {
                entityName = StripHashSuffix(node3D.Name.ToString());
            }

            bool hasBaseTransform = LevelRecordMetadata.TryGetBaseTransform(node3D, out Transform3D baseTransform);
            Transform3D currentRegionTransform = LevelRecordMetadata.ComputeRegionTransform(node3D, levelRoot);
            bool isNew = node3D.HasMeta(LevelRecordMetadata.IsNewPlacementMeta) &&
                         node3D.GetMeta(LevelRecordMetadata.IsNewPlacementMeta).AsBool();

            string modelPath = LevelRecordMetadata.FindModelPath(node3D);

            LevelNodeCategory category = node3D.HasMeta(LevelRecordMetadata.NodeCategoryMeta)
                ? (LevelNodeCategory)node3D.GetMeta(LevelRecordMetadata.NodeCategoryMeta).AsByte()
                : LevelNodeCategory.Prop;

            recordSnapshots.Add(new LevelSceneRecordSnapshot
            {
                RecordHash = recordHash,
                ParentHash = LevelRecordMetadata.GetParentHash(node3D),
                EntityName = entityName,
                Category = category,
                LayerName = effectiveLayerName,
                LayerTag = effectiveLayerTag,
                LoadState = effectiveLoadState,
                SourceDb = node3D.HasMeta(LevelRecordMetadata.SourceDbMeta)
                    ? node3D.GetMeta(LevelRecordMetadata.SourceDbMeta).AsString()
                    : string.Empty,
                ModelPath = modelPath,
                CurrentRegionTransform = currentRegionTransform,
                BaseRegionTransform = baseTransform,
                HasBaseTransform = hasBaseTransform,
                IsNewPlacement = isNew,
                BaseEntityName = keepsName ? entityName : baseEntityName,
                BaseLayerName = node3D.HasMeta(LevelRecordMetadata.BaseLayerNameMeta)
                    ? node3D.GetMeta(LevelRecordMetadata.BaseLayerNameMeta).AsString()
                    : null,
                BaseLoadState = BuiltLoadState(node3D),
                EditedSinceBuild = node3D.HasMeta(LevelRecordMetadata.EditedSinceBuildMeta),
            });
        }

        baselineSpawned = LevelRecordMetadata.ReadHashes(levelRoot, LevelRecordMetadata.SpawnedRecordHashesMeta);
    }

    private static GdbSaveLoadState? BuiltLoadState(Node3D node) =>
        node.HasMeta(LevelRecordMetadata.BaseLoadStateMeta)
            ? GdbSaveLoadStateExtensions.ParseLoadState(node.GetMeta(LevelRecordMetadata.BaseLoadStateMeta).AsString())
            : null;

    /// <summary>
    /// Pure-C# snapshot compiler: compares <paramref name="recordSnapshots"/> and <paramref name="layerSnapshots"/>
    /// against <paramref name="baseLevelView"/> and <paramref name="baseSaveDoc"/> and produces sparse
    /// <c>&lt;level&gt;.gdb.tu</c>, <c>globals/globals.gdb.tu</c>, and <c>&lt;level&gt;.save.tu</c> patches.
    /// <para>What the user did not touch since the level was built keeps whatever the mod's existing patches
    /// say about it: the level is built WITH the mod, so an earlier edit looks like the original there. What
    /// was touched is compared with <paramref name="baseLevelView"/> and <paramref name="baseSaveDoc"/> — the
    /// game's data with only the mods below this one — and taken out of the mod when it is back there.</para>
    /// <paramref name="presentRecords"/> are the records the scene still holds in any form; one of them is not
    /// a deletion even without a snapshot.
    /// </summary>
    public static LevelPatchCompileResult CompileSnapshots(
        string gdbSubPath,
        string? saveSubPath,
        IReadOnlyList<LevelSceneRecordSnapshot> recordSnapshots,
        IReadOnlyList<LevelSceneLayerSnapshot>? layerSnapshots,
        IReadOnlyCollection<uint>? baselineSpawnedHashes,
        GdbView? baseLevelView,
        GdbSaveDocument? baseSaveDoc,
        GdbMulti? supplementalMulti = null,
        GdbPatchDatabase? existingLevelPatch = null,
        GdbPatchDatabase? existingGlobalsPatch = null,
        SaveMapPatch? existingSavePatch = null,
        IReadOnlySet<uint>? presentRecords = null)
    {
        string resolvedSaveSubPath = !string.IsNullOrWhiteSpace(saveSubPath)
            ? saveSubPath!
            : Engine_LevelGdb.SiblingWithExtension(gdbSubPath, ".save");

        var result = new LevelPatchCompileResult
        {
            LevelGdbSubPath = NormalizeSubPath(gdbSubPath),
            LevelSaveSubPath = NormalizeSubPath(resolvedSaveSubPath),
            LevelGdbPatch = ClonePatchDatabase(existingLevelPatch),
            GlobalsGdbPatch = ClonePatchDatabase(existingGlobalsPatch),
            SavePatch = existingSavePatch is null
                ? new SaveMapPatch()
                : SaveMapPatch.Parse(existingSavePatch.SerializeToXml()),
        };
        result.EffectNamedEntityCount = result.SavePatch.Layers.Sum(
            l => l.UpsertedEntities.Count(e => IsEffectNodeName(e.EntityName)));

        baseSaveDoc ??= new GdbSaveDocument();

        var layerMap = new Dictionary<string, LevelSceneLayerSnapshot>(StringComparer.OrdinalIgnoreCase);
        if (layerSnapshots is not null)
        {
            foreach (LevelSceneLayerSnapshot ls in layerSnapshots)
            {
                if (string.IsNullOrEmpty(ls.LayerName) || ls.LoadState == GdbSaveLoadState.Unknown)
                {
                    continue;
                }

                layerMap[ls.LayerName] = ls;
                GdbSaveLayer? baseLayer = baseSaveDoc.FindLayer(ls.LayerName);
                GdbSaveLoadState? builtState = ls.BaseLoadState ?? baseLayer?.LoadState;
                if (!ls.EditedSinceBuild && builtState == ls.LoadState)
                {
                    continue;
                }

                result.EditedLayers.Add(ls.LayerName);
                if (baseLayer is not null && baseLayer.LoadState == ls.LoadState)
                {
                    SaveMapLayerPatch? overridden = result.SavePatch.Layers.Find(
                        l => string.Equals(l.LayerName, ls.LayerName, StringComparison.OrdinalIgnoreCase));
                    if (overridden?.LoadOverride is not null)
                    {
                        overridden.LoadOverride = null;
                        result.RevertedCount++;
                    }
                }
                else
                {
                    SaveMapLayerPatch lp = result.SavePatch.GetOrCreateLayer(
                        ls.LayerName, LayerTagFor(baseSaveDoc, ls.LayerName, ls.LayerTag));
                    lp.LoadOverride = ls.LoadState;
                    result.LayerStateOverrideCount++;
                }
            }
        }

        int unlistedRenames = 0;
        var liveHashes = new HashSet<uint>();
        foreach (LevelSceneRecordSnapshot snap in recordSnapshots)
        {
            // One that was already out of the world when the level was built (a deletion the mod holds) is
            // not deleted now.
            if (snap.RecordHash != 0 &&
                (!LevelRecordMetadata.IsAbyssCulled(snap.CurrentRegionTransform) ||
                 (!snap.EditedSinceBuild && WasCulledWhenBuilt(snap))))
            {
                liveHashes.Add(snap.RecordHash);
            }
        }

        if (presentRecords is not null)
        {
            liveHashes.UnionWith(presentRecords);
        }

        if (baselineSpawnedHashes is not null)
        {
            foreach (uint spawnedHash in baselineSpawnedHashes)
            {
                if (spawnedHash != 0 && !liveHashes.Contains(spawnedHash))
                {
                    result.EditedRecords.Add(spawnedHash);
                    result.DeletedRecordCount++;
                    if (!IsInBase(spawnedHash, baseSaveDoc, baseLevelView, supplementalMulti) &&
                        RemoveOwnPlacement(result.LevelGdbPatch, spawnedHash))
                    {
                        // An object only this mod adds: without its records there is nothing left to remove.
                        result.SavePatch.RemoveUpsert(spawnedHash);
                        result.SavePatch.RemovedEntities.Remove(spawnedHash);
                        continue;
                    }

                    result.SavePatch.RemoveEntity(spawnedHash);

                    // Abyss-cull deletion: emit Position = (0, -9999, 0), Scale = 0.0 in <level>.gdb.tu
                    // so the native Xbox 360 guest engine culls the entity out of the playable world:
                    GdbPatchDatabase targetDb = result.LevelGdbPatch;
                    GdbView? ownerView = ResolveRecordView(spawnedHash, baseLevelView, supplementalMulti);
                    EmitRecordTransformEntries(
                        targetDb,
                        ownerView,
                        spawnedHash,
                        0,
                        string.Empty,
                        string.Empty,
                        new Transform3D(Basis.FromScale(Vector3.Zero), new Vector3(0f, -9999f, 0f)),
                        isNewPlacement: false);
                    ClearRecordTransformEntries(result.GlobalsGdbPatch, ownerView, spawnedHash);
                }
            }
        }

        foreach (LevelSceneRecordSnapshot snap in recordSnapshots)
        {
            if (snap.RecordHash == 0 || LevelRecordMetadata.IsAbyssCulled(snap.CurrentRegionTransform))
            {
                continue;
            }

            GdbView? ownerView = null;
            // A deletion the scene took back: the node is there again after the save that removed it (undo),
            // or was restored from outside the world.
            bool isBack = (baselineSpawnedHashes is not null && !baselineSpawnedHashes.Contains(snap.RecordHash)) ||
                          WasCulledWhenBuilt(snap);
            bool isEdited = snap.EditedSinceBuild || isBack;
            bool isNewPlacement = (snap.IsNewPlacement && !baseSaveDoc.TryGetEntity(snap.RecordHash, out _, out _)) ||
                                  (isBack && !IsInBase(snap.RecordHash, baseSaveDoc, baseLevelView, supplementalMulti));
            if (baseLevelView is not null)
            {
                ownerView = ResolveRecordView(snap.RecordHash, baseLevelView, supplementalMulti);
            }
            snap.IsNewPlacement = isNewPlacement;

            string effectiveLayerName = string.IsNullOrWhiteSpace(snap.LayerName) ? "DefaultLayer" : snap.LayerName;
            string effectiveLayerTag = LayerTagFor(baseSaveDoc, effectiveLayerName, snap.LayerTag);
            GdbSaveLoadState effectiveLoadState = snap.LoadState;

            bool hasBaseSaveEntry = baseSaveDoc.TryGetEntity(snap.RecordHash, out GdbSaveEntityEntry baseSaveEntry, out _);

            GdbSaveLoadState layerLoadState = DetermineLayerLoadState(effectiveLayerName, layerMap, baseSaveDoc, result.SavePatch);
            string builtLayerName = snap.BaseLayerName ?? (hasBaseSaveEntry ? baseSaveEntry.LayerName : effectiveLayerName);
            string builtName = snap.BaseEntityName ?? (hasBaseSaveEntry ? baseSaveEntry.EntityName : snap.EntityName);
            bool renamed = !string.Equals(builtName, snap.EntityName, StringComparison.Ordinal);
            bool layerChanged = renamed ||
                !string.Equals(builtLayerName, effectiveLayerName, StringComparison.OrdinalIgnoreCase) ||
                effectiveLoadState != (snap.BaseLoadState ?? layerLoadState);
            bool moved = snap.HasBaseTransform &&
                !GdbTransformMath.AreTransformsEquivalent(snap.CurrentRegionTransform, snap.BaseRegionTransform);
            if ((isEdited || moved || layerChanged) && result.SavePatch.RemovedEntities.Remove(snap.RecordHash))
            {
                // The mod holds it as deleted, but this level was built without the mod: its place comes back too.
                isEdited = true;
            }
            // A deletion taken back: the level was built without the entity's layer, so what the node says of
            // it is only the default, unless the user chose another since.
            bool layerTouched = layerChanged || isNewPlacement ||
                (isEdited && !(hasBaseSaveEntry && WasCulledWhenBuilt(snap)));
            // An entity the game leaves without a name is shown by its node's.
            string savedName = !renamed && hasBaseSaveEntry && string.IsNullOrEmpty(baseSaveEntry.EntityName)
                ? string.Empty
                : snap.EntityName;

            bool loadStateOverridden = false;
            if (layerTouched && effectiveLoadState != GdbSaveLoadState.Unknown && effectiveLoadState != layerLoadState)
            {
                string stateSuffix = "_" + effectiveLoadState.ToXmlAttribute();
                if (!effectiveLayerName.EndsWith(stateSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    effectiveLayerName += stateSuffix;
                    effectiveLayerTag = $"id_{Engine_GameHash.Fnv1(effectiveLayerName):X8}";
                }

                SaveMapLayerPatch subLayerPatch = result.SavePatch.GetOrCreateLayer(effectiveLayerName, effectiveLayerTag);
                if (subLayerPatch.LoadOverride != effectiveLoadState)
                {
                    subLayerPatch.LoadOverride = effectiveLoadState;
                    result.LayerStateOverrideCount++;
                }
                loadStateOverridden = true;
            }

            if (isNewPlacement)
            {
                result.SavePatch.UpsertEntity(effectiveLayerName, snap.RecordHash, snap.EntityName, effectiveLayerTag);
                result.NewPlacementCount++;
            }
            else if (layerTouched)
            {
                SaveMapLayerPatch? heldLayer = result.SavePatch.Layers.Find(
                    l => l.UpsertedEntities.Exists(e => e.RecordHash == snap.RecordHash));
                // An object the game's layer map does not list is shown outside its layers. In any other place it
                // was put into one, by this edit or an earlier one.
                bool layerDiffers = hasBaseSaveEntry
                    ? !string.Equals(baseSaveEntry.LayerName, effectiveLayerName, StringComparison.OrdinalIgnoreCase)
                    : loadStateOverridden ||
                      !string.Equals(effectiveLayerName, Engine_LevelProps.UnassignedLayerName, StringComparison.OrdinalIgnoreCase);
                if (layerDiffers || (hasBaseSaveEntry && !string.Equals(baseSaveEntry.EntityName, savedName, StringComparison.Ordinal)))
                {
                    result.EditedRecords.Add(snap.RecordHash);
                    bool alreadyHeld = result.SavePatch.Layers.Exists(l =>
                        string.Equals(l.LayerName, effectiveLayerName, StringComparison.OrdinalIgnoreCase) &&
                        l.UpsertedEntities.Contains((snap.RecordHash, savedName)));
                    result.SavePatch.UpsertEntity(effectiveLayerName, snap.RecordHash, savedName, effectiveLayerTag);
                    if (layerDiffers && !alreadyHeld)
                    {
                        result.LayerMoveCount++;
                    }
                    if (renamed && !alreadyHeld)
                    {
                        result.RenameCount++;
                    }
                }
                else
                {
                    if (heldLayer is not null)
                    {
                        result.EditedRecords.Add(snap.RecordHash);
                        result.SavePatch.RemoveUpsert(snap.RecordHash);
                    }
                    if (renamed && !hasBaseSaveEntry)
                    {
                        unlistedRenames++;
                    }
                }
            }

            bool transformChanged = isNewPlacement || isEdited || moved;
            if (!transformChanged)
            {
                continue;
            }

            bool hasOriginal = TryLookupBaseTransform(snap.RecordHash, baseLevelView, supplementalMulti, out Transform3D original);
            if (!isNewPlacement && !hasOriginal && snap.HasBaseTransform && !isBack &&
                result.LevelGdbPatch.Entries.TrueForAll(e => e.Id != snap.RecordHash) &&
                GdbTransformMath.AreTransformsEquivalent(snap.CurrentRegionTransform, snap.BaseRegionTransform))
            {
                // Edited in some other way (its layer, its name), and nothing states a place for it.
                continue;
            }

            result.EditedRecords.Add(snap.RecordHash);
            if (!isNewPlacement && hasOriginal &&
                GdbTransformMath.AreTransformsEquivalent(snap.CurrentRegionTransform, original))
            {
                GdbView? cleanView = ownerView ?? ResolveRecordView(snap.RecordHash, baseLevelView, supplementalMulti);
                if (ClearRecordTransformEntries(result.LevelGdbPatch, cleanView, snap.RecordHash))
                {
                    result.RevertedCount++;
                }
                ClearRecordTransformEntries(result.GlobalsGdbPatch, cleanView, snap.RecordHash);
                continue;
            }

            if (!isNewPlacement)
            {
                result.ModifiedTransformCount++;
            }

            // In the 3D Level Editor, all entity transform edits belong to this level's GDB Title Update (<level>.gdb.tu).
            // They should NEVER pollute globals/globals.gdb.tu, even if the entity's base archetype originated from globals.gdb.
            GdbPatchDatabase targetDb = result.LevelGdbPatch;
            ownerView ??= ResolveRecordView(snap.RecordHash, baseLevelView, supplementalMulti);

            EmitRecordTransformEntries(
                targetDb,
                ownerView,
                snap.RecordHash,
                snap.ParentHash,
                snap.EntityName,
                snap.ModelPath,
                snap.CurrentRegionTransform,
                isNewPlacement,
                statesScale: hasOriginal && MathF.Abs(original.Basis.X.Length() - 1f) > 1e-3f);

            // Clean up any stale record entries in GlobalsGdbPatch that might have been saved by earlier buggy versions:
            ClearRecordTransformEntries(result.GlobalsGdbPatch, ownerView, snap.RecordHash);
        }

        if (result.NewPlacementCount > 0)
        {
            result.Notes.Add(
                "Copies and other new objects are kept in the mod, but neither the game nor the editor shows them yet: " +
                "they will be missing when the level is opened again.");
        }

        if (unlistedRenames > 0)
        {
            result.Notes.Add(
                $"{unlistedRenames} new name(s) were not saved: the game's layer map does not list those objects. " +
                "Move them into a layer to name them.");
        }

        DropDanglingAliases(result.LevelGdbPatch);
        DropDanglingAliases(result.GlobalsGdbPatch);
        return result;
    }

    /// <summary>
    /// Compiles and persists a <see cref="LevelScene"/>'s edits directly into the active <c>.f2mod</c> package
    /// (writing <c>&lt;level&gt;.gdb.tu</c>, optional <c>globals/globals.gdb.tu</c>, and <c>&lt;level&gt;.save.tu</c>),
    /// and updates the baseline transforms on the scene nodes so subsequent saves only diff new changes.
    /// </summary>
    public static bool SaveToModPackage(
        Node3D levelRoot,
        string modPackagePath,
        GdbView? baseLevelView,
        GdbSaveDocument? baseSaveDoc,
        GdbMulti? supplementalMulti,
        out LevelPatchCompileResult result,
        out string error)
    {
        error = string.Empty;
        string gdbSubPath = levelRoot.HasMeta(LevelRecordMetadata.LevelGdbPathMeta)
            ? NormalizeSubPath(levelRoot.GetMeta(LevelRecordMetadata.LevelGdbPathMeta).AsString())
            : string.Empty;

        string saveSubPath = levelRoot.HasMeta(LevelRecordMetadata.LevelSavePathMeta)
            ? NormalizeSubPath(levelRoot.GetMeta(LevelRecordMetadata.LevelSavePathMeta).AsString())
            : Engine_LevelGdb.SiblingWithExtension(gdbSubPath, ".save");

        result = new LevelPatchCompileResult();
        if (!TryReadExistingPatches(modPackagePath, gdbSubPath, saveSubPath, out LevelModPatches existing, out error))
        {
            return false;
        }

        string? savedInto = LeaveEditsToTheModTheyWereSavedInto(levelRoot, modPackagePath);
        result = Compile(
            levelRoot,
            baseLevelView,
            baseSaveDoc,
            supplementalMulti,
            existing.Level,
            existing.Globals,
            existing.Save);
        if (savedInto is not null)
        {
            result.Notes.Add(
                $"What was saved into '{savedInto}' before stays there. Only what changed since then goes into " +
                $"'{Path.GetFileNameWithoutExtension(modPackagePath)}'.");
        }

        if (!WriteCompileResultToModPackage(modPackagePath, result, out error, existing))
        {
            return false;
        }

        // Commit the new baseline state to the scene nodes:
        CommitBaselineStateToScene(levelRoot, result);
        RememberSavedState(levelRoot, modPackagePath, baseSaveDoc);
        return true;
    }

    /// <summary>
    /// Persists a <see cref="LevelPatchCompileResult"/> into <paramref name="modPackagePath"/> via
    /// <see cref="F2ModPackage.IncrementalSync"/>. With <paramref name="existing"/>, what the package holds
    /// now, only the files that differ are written, and none when none does.
    /// </summary>
    public static bool WriteCompileResultToModPackage(
        string modPackagePath,
        LevelPatchCompileResult result,
        out string error,
        LevelModPatches? existing = null)
    {
        error = string.Empty;
        if (string.IsNullOrEmpty(result.LevelGdbTuSubPath))
        {
            error = "Level root is missing gdb_level_path metadata.";
            return false;
        }

        const string globalsTuSubPath = "globals/globals.gdb.tu";
        var upserts = new List<(string VirtualPath, byte[] Data)>();
        var removals = new List<string>();

        void Stage(string subPath, byte[]? data, bool wasThere, byte[]? held)
        {
            if (existing is not null && (data is null ? !wasThere : held is not null && data.AsSpan().SequenceEqual(held)))
            {
                return;
            }

            if (data is not null)
            {
                upserts.Add((subPath, data));
            }
            else
            {
                removals.Add(subPath);
            }
        }

        static byte[]? Gdb(GdbPatchDatabase? patch) =>
            patch is { Entries.Count: > 0 } ? GdbWriter.Serialize(patch) : null;
        static byte[]? Save(SaveMapPatch? patch) =>
            patch is { IsEmpty: false } ? patch.SerializeToUtf8() : null;

        try
        {
            Stage(result.LevelGdbTuSubPath, Gdb(result.LevelGdbPatch), existing?.Level is not null, Gdb(existing?.Level));
            if (result.GlobalsGdbPatch.Entries.Count > 0)
            {
                Stage(globalsTuSubPath, Gdb(result.GlobalsGdbPatch), existing?.Globals is not null, Gdb(existing?.Globals));
            }

            if (!string.IsNullOrEmpty(result.LevelSaveTuSubPath))
            {
                Stage(result.LevelSaveTuSubPath, Save(result.SavePatch), existing?.Save is not null, Save(existing?.Save));
            }

            if (existing is not null && upserts.Count == 0 && removals.Count == 0)
            {
                result.NothingToSave = true;
                return true;
            }

            string? dir = Path.GetDirectoryName(modPackagePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (!File.Exists(modPackagePath))
            {
                string modName = Path.GetFileNameWithoutExtension(modPackagePath);
                ModWorkspace.CreateModPackage(dir ?? string.Empty, modName, out _, out _);
            }

            if (!F2ModPackage.IncrementalSync(modPackagePath, upserts, removals))
            {
                error = $"'{Path.GetFileName(modPackagePath)}' could not be written.";
                return false;
            }

            // The sync appends and leaves the replaced data behind, as every Mod Studio save clears up too.
            F2ModPackage.Defragment(modPackagePath, out _);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// What a mod package holds for a level. False when it has something there that does not read: saving
    /// would replace it with this session's edits alone.
    /// </summary>
    public static bool TryReadExistingPatches(
        string modPackagePath,
        string gdbSubPath,
        string saveSubPath,
        out LevelModPatches existing,
        out string error)
    {
        existing = new LevelModPatches();
        error = string.Empty;
        if (!File.Exists(modPackagePath))
        {
            return true;
        }

        if (!F2ModPackage.TryOpen(modPackagePath, out F2ModPackage? package, out string openError) || package is null)
        {
            error = $"'{Path.GetFileName(modPackagePath)}' could not be read, so nothing was saved: {openError}";
            return false;
        }

        using (package)
        {
            byte[]? Read(string subPath) =>
                subPath.Length != 0 && package.TryGetEntry(subPath + ".tu", out F2ModEntry? entry) && entry is not null
                    ? package.ReadEntryBytes(entry)
                    : null;

            GdbPatchDatabase? level = null;
            GdbPatchDatabase? globals = null;
            SaveMapPatch? save = null;
            string damaged = string.Empty;
            if (!TryReadGdbPatch(Read(gdbSubPath), out level))
            {
                damaged = gdbSubPath;
            }
            else if (!TryReadGdbPatch(Read("globals/globals.gdb"), out globals))
            {
                damaged = "globals/globals.gdb";
            }
            else if (Read(saveSubPath) is { } saveBytes && !SaveMapPatch.TryParse(saveBytes, out save))
            {
                damaged = saveSubPath;
            }

            if (damaged.Length != 0)
            {
                error = $"'{damaged}.tu' in '{Path.GetFileName(modPackagePath)}' does not read, so nothing was saved.";
                return false;
            }

            existing = new LevelModPatches { Level = level, Globals = globals, Save = save };
            return true;
        }
    }

    private static bool TryReadGdbPatch(byte[]? bytes, out GdbPatchDatabase? patch)
    {
        patch = null;
        if (bytes is null)
        {
            return true;
        }

        if (!GdbView.TryParse(bytes, out _, out _))
        {
            return false;
        }

        patch = GdbPatchBuilder.LoadOrCreatePatchDatabase(bytes);
        return true;
    }

    /// <summary>
    /// Refreshes <c>gdb_spawned_record_hashes</c> on <paramref name="levelRoot"/> after a successful save
    /// without mutating vanilla baselines or clearing new-placement flags, so subsequent saves continue
    /// to diff correctly against vanilla and preserve all mod records.
    /// </summary>
    public static void CommitBaselineStateToScene(Node3D levelRoot, LevelPatchCompileResult result)
    {
        var liveNodesByHash = new Dictionary<uint, Node3D>();
        var layerContainers = new Dictionary<string, Node3D>(StringComparer.OrdinalIgnoreCase);
        CollectSceneNodesRecursive(levelRoot, liveNodesByHash, layerContainers, null);

        LevelRecordMetadata.WriteHashes(
            levelRoot,
            LevelRecordMetadata.SpawnedRecordHashesMeta,
            LevelRecordMetadata.CollectPresentRecordHashes(levelRoot));
        foreach (var (hash, node) in liveNodesByHash)
        {
            if (result.EditedRecords.Contains(hash))
            {
                node.SetMeta(LevelRecordMetadata.EditedSinceBuildMeta, true);
            }
        }

        foreach (var (layerName, container) in layerContainers)
        {
            if (result.EditedLayers.Contains(layerName))
            {
                container.SetMeta(LevelRecordMetadata.EditedSinceBuildMeta, true);
            }
        }
    }

    /// <summary>
    /// Keeps, on every node a save has looked at, the state it was saved in and into which mod, for
    /// <see cref="LeaveEditsToTheModTheyWereSavedInto"/>.
    /// </summary>
    private static void RememberSavedState(Node3D levelRoot, string modPackagePath, GdbSaveDocument? baseSaveDoc)
    {
        levelRoot.SetMeta(LevelRecordMetadata.SavedIntoMeta, Path.GetFileName(modPackagePath));
        var records = new Dictionary<uint, Node3D>();
        var layers = new Dictionary<string, Node3D>(StringComparer.OrdinalIgnoreCase);
        CollectSceneNodesRecursive(levelRoot, records, layers, baseSaveDoc);
        foreach (Node3D node in records.Values.Where(n => n.HasMeta(LevelRecordMetadata.EditedSinceBuildMeta)))
        {
            ResolveEffectiveNodeLayerAndState(
                node, baseSaveDoc ?? new GdbSaveDocument(), out string layer, out _, out GdbSaveLoadState state);
            node.SetMeta(LevelRecordMetadata.SavedStateMeta, new Godot.Collections.Array
            {
                LevelRecordMetadata.ComputeRegionTransform(node, levelRoot),
                LevelRecordMetadata.GetEntityName(node),
                layer,
                state.ToXmlAttribute(),
            });
        }

        foreach (Node3D container in layers.Values.Where(n => n.HasMeta(LevelRecordMetadata.EditedSinceBuildMeta)))
        {
            container.SetMeta(
                LevelRecordMetadata.SavedStateMeta, container.GetMeta(LevelRecordMetadata.LayerLoadStateMeta));
        }
    }

    /// <summary>
    /// The active mod changed since the last save: what that save wrote belongs to the other mod, so its state
    /// is what this mod's edits start from. The other mod's name, or null when it is the same mod as before.
    /// </summary>
    private static string? LeaveEditsToTheModTheyWereSavedInto(Node3D levelRoot, string modPackagePath)
    {
        string before = levelRoot.HasMeta(LevelRecordMetadata.SavedIntoMeta)
            ? levelRoot.GetMeta(LevelRecordMetadata.SavedIntoMeta).AsString()
            : string.Empty;
        if (before.Length == 0 || string.Equals(before, Path.GetFileName(modPackagePath), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        bool any = false;
        void Visit(Node node)
        {
            if (node is Node3D node3D && node3D.HasMeta(LevelRecordMetadata.SavedStateMeta))
            {
                any = true;
                Variant saved = node3D.GetMeta(LevelRecordMetadata.SavedStateMeta);
                if (LevelRecordMetadata.IsLayerContainer(node3D))
                {
                    node3D.SetMeta(LevelRecordMetadata.BaseLoadStateMeta, saved);
                }
                else
                {
                    Godot.Collections.Array state = saved.AsGodotArray();
                    node3D.SetMeta(LevelRecordMetadata.BaseTransformMeta, state[0]);
                    node3D.SetMeta(LevelRecordMetadata.BaseEntityNameMeta, state[1]);
                    node3D.SetMeta(LevelRecordMetadata.BaseLayerNameMeta, state[2]);
                    node3D.SetMeta(LevelRecordMetadata.BaseLoadStateMeta, state[3]);
                    node3D.SetMeta(LevelRecordMetadata.IsNewPlacementMeta, false);
                }

                node3D.RemoveMeta(LevelRecordMetadata.EditedSinceBuildMeta);
                node3D.RemoveMeta(LevelRecordMetadata.SavedStateMeta);
            }

            int count = node.GetChildCount();
            for (int i = 0; i < count; i++)
            {
                Visit(node.GetChild(i));
            }
        }

        Visit(levelRoot);
        return any ? Path.GetFileNameWithoutExtension(before) : null;
    }

    /// <summary>
    /// The mods in <paramref name="above"/>, loaded after the one just saved, that state a place, a name or a
    /// layer of their own for some of <paramref name="records"/>, each with how many: there theirs wins.
    /// </summary>
    public static List<(string Mod, int Records)> FindOverridingMods(
        string gdbSubPath,
        byte[] baseGdb,
        string saveSubPath,
        GdbSaveDocument baseSave,
        IReadOnlyList<ModOverlay> above,
        IReadOnlyCollection<uint> records,
        GdbMulti? supplementalMulti)
    {
        var overriding = new List<(string, int)>();
        foreach (ModOverlay overlay in records.Count == 0 ? Array.Empty<ModOverlay>() : above)
        {
            (byte[] gdb, GdbSaveDocument save) = GdbPatchCompositor.ComposeLevel(
                gdbSubPath, baseGdb, saveSubPath, baseSave, new[] { overlay });
            if ((ReferenceEquals(gdb, baseGdb) && ReferenceEquals(save, baseSave)) ||
                !GdbView.TryParse(baseGdb, out GdbView below, out _) || !GdbView.TryParse(gdb, out GdbView view, out _))
            {
                continue;
            }

            int count = records.Count(record =>
            {
                bool had = TryLookupBaseTransform(record, below, supplementalMulti, out Transform3D was);
                bool has = TryLookupBaseTransform(record, view, supplementalMulti, out Transform3D now);
                bool listed = baseSave.TryGetEntity(record, out GdbSaveEntityEntry wasEntry, out _);
                bool lists = save.TryGetEntity(record, out GdbSaveEntityEntry nowEntry, out _);
                return had != has || (had && !GdbTransformMath.AreTransformsEquivalent(was, now)) ||
                    listed != lists || wasEntry.LayerName != nowEntry.LayerName || wasEntry.EntityName != nowEntry.EntityName;
            });
            if (count > 0)
            {
                overriding.Add((overlay.Name, count));
            }
        }

        return overriding;
    }

    /// <summary>
    /// Whether the mount can put this level's patches of <paramref name="mods"/> (every enabled mod and the one
    /// just saved, lowest priority first) together into the one file the game loads. A save that wrote its
    /// file is not yet a change the game sees: where the mount refuses the combined patch, the level loads
    /// with none of the mods' changes. Empty when it combines, else what the user should be told.
    /// </summary>
    public static string CheckLevelCombines(string gdbSubPath, byte[] baseGdb, IReadOnlyList<ModOverlay> mods) =>
        CheckLevelCombines(gdbSubPath, mods, () => GdbPatchCompositor.ComposeLevelPatch(gdbSubPath, baseGdb, mods));

    /// <summary><see cref="CheckLevelCombines(string, byte[], IReadOnlyList{ModOverlay})"/> over any way of
    /// putting the patches together.</summary>
    internal static string CheckLevelCombines(string gdbSubPath, IReadOnlyList<ModOverlay> mods, Func<byte[]?> compose)
    {
        try
        {
            compose();
            return string.Empty;
        }
        catch (InvalidOperationException e)
        {
            string among = mods.Count > 1 ? $" (mods: {string.Join(", ", mods.Select(m => m.Name))})" : string.Empty;
            return $"The game will not load the changes to this level: the patches for '{NormalizeSubPath(gdbSubPath)}' " +
                   $"cannot be put together{among}. {e.Message.TrimEnd('.')}.";
        }
    }

    /// <summary>
    /// Takes a record's placement out of <paramref name="targetDb"/>: only the values a level save writes, so
    /// what the Mod Studio changed on the same records stays. True when there was something to take out.
    /// </summary>
    public static bool ClearRecordTransformEntries(
        GdbPatchDatabase targetDb,
        GdbView? ownerView,
        uint recordHash)
    {
        bool removed = false;
        if (ownerView is not null &&
            ownerView.TryLookup(recordHash, out int recordIndex) &&
            TryFindTransformHierarchy(
                ownerView,
                recordIndex,
                out uint transformOwnerHash,
                out _,
                out uint posVecHash,
                out uint rotVecHash,
                out _))
        {
            removed |= RemoveProperties(targetDb, posVecHash, _ => true);
            removed |= RemoveProperties(targetDb, rotVecHash, _ => true);
            removed |= RemoveProperties(targetDb, transformOwnerHash, IsPlacementProperty);
        }

        OwnRecordHashes own = OwnRecordHashes.Of(recordHash);
        removed |= GdbPatchBuilder.RemoveEntry(targetDb, own.Position);
        removed |= GdbPatchBuilder.RemoveEntry(targetDb, own.Rotation);
        removed |= GdbPatchBuilder.RemoveEntry(targetDb, own.Transform);
        removed |= GdbPatchBuilder.RemoveEntry(targetDb, own.Mesh);
        removed |= RemoveProperties(
            targetDb,
            recordHash,
            p => IsPlacementProperty(p) || p.Value == own.Transform || p.Value == own.Mesh);
        return removed;
    }

    /// <summary>The records a level save adds for an object the level has no placement for.</summary>
    private readonly record struct OwnRecordHashes(uint Transform, uint Position, uint Rotation, uint Mesh)
    {
        public static OwnRecordHashes Of(uint recordHash) => new(
            Engine_GameHash.Fnv1($"0x{recordHash:X8}_TransformComponent"),
            Engine_GameHash.Fnv1($"0x{recordHash:X8}_Position"),
            Engine_GameHash.Fnv1($"0x{recordHash:X8}_Rotation"),
            Engine_GameHash.Fnv1($"0x{recordHash:X8}_StaticMeshComponent"));
    }

    private static bool IsPlacementProperty(GdbPatchProperty property) =>
        property.NameHash == GdbHash.Position ||
        property.NameHash == GdbHash.Rotation ||
        property.NameHash == HashScale;

    /// <summary>Removes the matching properties of one entry, and the entry when it states nothing else.</summary>
    private static bool RemoveProperties(GdbPatchDatabase db, uint id, Predicate<GdbPatchProperty> match)
    {
        GdbPatchEntry? entry = id == 0 ? null : db.Entries.Find(e => e.Id == id);
        if (entry is null || entry.Properties.RemoveAll(match) == 0)
        {
            return false;
        }

        if (entry.Properties.TrueForAll(p => p.NameHash == GdbView.HashParent))
        {
            db.Entries.Remove(entry);
        }

        return true;
    }

    /// <summary>Drops the records of an object this patch itself added; false when it added none.</summary>
    private static bool RemoveOwnPlacement(GdbPatchDatabase db, uint recordHash)
    {
        OwnRecordHashes own = OwnRecordHashes.Of(recordHash);
        if (!GdbPatchBuilder.RemoveEntry(db, own.Transform))
        {
            return false;
        }

        GdbPatchBuilder.RemoveEntry(db, own.Position);
        GdbPatchBuilder.RemoveEntry(db, own.Rotation);
        GdbPatchBuilder.RemoveEntry(db, own.Mesh);
        GdbPatchBuilder.RemoveEntry(db, recordHash);
        return true;
    }

    /// <summary>A second name of an entry that was taken out goes with it: the writer refuses one that names nothing.</summary>
    private static void DropDanglingAliases(GdbPatchDatabase db)
    {
        if (db.Aliases.Count != 0)
        {
            var held = db.Entries.Select(e => e.Id).ToHashSet();
            db.Aliases.RemoveAll(a => !held.Contains(a.TargetEntryId));
        }
    }

    private static bool WasCulledWhenBuilt(LevelSceneRecordSnapshot snap) =>
        snap.HasBaseTransform && LevelRecordMetadata.IsAbyssCulled(snap.BaseRegionTransform);

    /// <summary>Whether the game's data, with the mods below this one, holds the record.</summary>
    private static bool IsInBase(uint recordHash, GdbSaveDocument baseSaveDoc, GdbView? baseLevelView, GdbMulti? supplementalMulti) =>
        baseSaveDoc.TryGetEntity(recordHash, out _, out _) ||
        (baseLevelView is not null && baseLevelView.TryLookup(recordHash, out _)) ||
        (supplementalMulti is not null && supplementalMulti.TryLookup(recordHash, out GdbCursor cursor) && cursor.Valid);

    /// <summary>Where the game's data, with the mods below this one, places a record.</summary>
    public static bool TryLookupBaseTransform(
        uint recordHash,
        GdbView? baseLevelView,
        GdbMulti? supplementalMulti,
        out Transform3D transform)
    {
        transform = Transform3D.Identity;
        if (baseLevelView is not null &&
            Engine_GdbPlacements.TryLookupPlacement(baseLevelView, recordHash, string.Empty, true, out GdbPlacement placement))
        {
            transform = GdbTransformMath.BuildTransform(placement);
            return true;
        }

        foreach (GdbView view in supplementalMulti?.Views ?? Enumerable.Empty<GdbView>())
        {
            if (Engine_GdbPlacements.TryLookupSharedPlacement(view, baseLevelView, recordHash, string.Empty, true, out placement))
            {
                transform = GdbTransformMath.BuildTransform(placement);
                return true;
            }
        }

        return false;
    }

    /// <summary>The layer's own tag in the game's file, which a level need not derive from the name.</summary>
    private static string LayerTagFor(GdbSaveDocument baseSaveDoc, string layerName, string nodeTag)
    {
        string? stated = baseSaveDoc.FindLayer(layerName)?.LayerTag;
        if (!string.IsNullOrWhiteSpace(stated))
        {
            return stated;
        }

        return !string.IsNullOrWhiteSpace(nodeTag) ? nodeTag
            : layerName.Equals("DefaultLayer", StringComparison.OrdinalIgnoreCase) ? "id_5A4CBED4"
            : $"id_{Engine_GameHash.Fnv1(layerName):X8}";
    }

    /// <summary><c>Fx_&lt;hash&gt;_&lt;n&gt;</c>: the name Engine_LevelFx gives an effect node, never an entity's.</summary>
    private static bool IsEffectNodeName(string name) =>
        name.Length > 12 && name.StartsWith("Fx_", StringComparison.Ordinal) && name[11] == '_' &&
        name.AsSpan(3, 8).IndexOfAnyExcept("0123456789ABCDEF") < 0 &&
        name.AsSpan(12).IndexOfAnyExceptInRange('0', '9') < 0;

    private static void EmitRecordTransformEntries(
        GdbPatchDatabase targetDb,
        GdbView? ownerView,
        uint recordHash,
        uint parentHash,
        string entityName,
        string modelPath,
        Transform3D regionTransform,
        bool isNewPlacement,
        bool statesScale = false)
    {
        GdbTransformMath.ExtractGdbTransform(
            regionTransform,
            out float gx,
            out float gy,
            out float gz,
            out float rx,
            out float ry,
            out float rz,
            out float scale);
        // No larger than the reader takes, or the object would come back at size 1.
        scale = MathF.Min(scale, GdbTransformMath.MaxScale);
        float yaw = rx;

        uint rawX = BitConverter.SingleToUInt32Bits(gx);
        uint rawY = BitConverter.SingleToUInt32Bits(gy);
        uint rawZ = BitConverter.SingleToUInt32Bits(gz);
        uint rawRx = BitConverter.SingleToUInt32Bits(rx);
        uint rawRy = BitConverter.SingleToUInt32Bits(ry);
        uint rawRz = BitConverter.SingleToUInt32Bits(rz);
        uint rawYaw = BitConverter.SingleToUInt32Bits(yaw);
        uint rawScale = BitConverter.SingleToUInt32Bits(scale);

        // Fable 3 places with a quaternion (Engine_GdbPlacements), Fable 2 with angles.
        bool isFable3 = Engine_Title.Active == Engine_Title.Fable3;
        Quaternion quaternion = isFable3 && scale > 0f
            ? GdbTransformMath.ExtractGuestQuaternion(regionTransform.Basis)
            : Quaternion.Identity;

        void SetRotation(GdbPatchEntry entry, bool asQuaternion)
        {
            SetProperty(entry, GdbView.HashVecX, GdbFieldType.Float, asQuaternion ? BitConverter.SingleToUInt32Bits(quaternion.X) : rawRx);
            SetProperty(entry, GdbView.HashVecY, GdbFieldType.Float, asQuaternion ? BitConverter.SingleToUInt32Bits(quaternion.Y) : rawRy);
            SetProperty(entry, GdbView.HashVecZ, GdbFieldType.Float, asQuaternion ? BitConverter.SingleToUInt32Bits(quaternion.Z) : rawRz);
            if (asQuaternion)
            {
                targetDb.Names[GdbView.HashVecW] = "W";
                SetProperty(entry, GdbView.HashVecW, GdbFieldType.Float, BitConverter.SingleToUInt32Bits(quaternion.W));
            }
        }

        targetDb.Names[GdbHash.Position] = "Position";
        targetDb.Names[GdbHash.Rotation] = "Rotation";
        targetDb.Names[GdbView.HashVecX] = "X";
        targetDb.Names[GdbView.HashVecY] = "Y";
        targetDb.Names[GdbView.HashVecZ] = "Z";
        // Case 1: Existing record in ownerView with a discoverable Transform component + Position Vec3:
        if (!isNewPlacement &&
            ownerView is not null &&
            ownerView.TryLookup(recordHash, out int recordIndex) &&
            TryFindTransformHierarchy(
                ownerView,
                recordIndex,
                out uint transformOwnerHash,
                out int transformOwnerIndex,
                out uint posVecHash,
                out uint rotVecHash,
                out bool rotationIsScalarFloat))
        {
            byte posFlags = ownerView.TryLookup(posVecHash, out int posIdx)
                ? ownerView.RecordSchemaFlags(posIdx)
                : (byte)0x01;
            var posEntry = GetOrCreateEntry(targetDb, posVecHash, posFlags);
            SetProperty(posEntry, GdbView.HashVecX, GdbFieldType.Float, rawX);
            SetProperty(posEntry, GdbView.HashVecY, GdbFieldType.Float, rawY);
            SetProperty(posEntry, GdbView.HashVecZ, GdbFieldType.Float, rawZ);

            byte ownerFlags = ownerView.RecordSchemaFlags(transformOwnerIndex);
            var ownerEntry = GetOrCreateEntry(targetDb, transformOwnerHash, ownerFlags);
            SetProperty(ownerEntry, GdbHash.Position, GdbFieldType.Reference, posVecHash);

            bool isPureYaw = MathF.Abs(ry) <= 1e-4f && MathF.Abs(rz) <= 1e-4f;
            if (rotationIsScalarFloat && isPureYaw)
            {
                SetProperty(ownerEntry, GdbHash.Rotation, GdbFieldType.Float, rawYaw);
            }
            else
            {
                uint effectiveRotHash = rotVecHash != 0
                    ? rotVecHash
                    : Engine_GameHash.Fnv1($"0x{recordHash:X8}_Rotation");
                byte rotFlags = rotVecHash != 0 && ownerView.TryLookup(rotVecHash, out int rotIdx)
                    ? ownerView.RecordSchemaFlags(rotIdx)
                    : posFlags;

                var rotEntry = GetOrCreateEntry(targetDb, effectiveRotHash, rotFlags);
                bool statesAngles = rotVecHash != 0 &&
                    (!ownerView.TryReadVecWRef(rotVecHash, out float w) || MathF.Abs(w) > 1.003f);
                SetRotation(rotEntry, asQuaternion: isFable3 && !statesAngles);

                SetProperty(ownerEntry, GdbHash.Rotation, GdbFieldType.Reference, effectiveRotHash);
            }

            // A size this mod wrote before, such as the 0 of a deletion, must not outlive this edit.
            bool hadScale = statesScale || ownerEntry.Properties.Exists(p => p.NameHash == HashScale) ||
                ownerView.TryFindLocalRaw(transformOwnerIndex, HashScale, (int)GdbFieldType.Float, out _, out _);
            if (hadScale || MathF.Abs(scale - 1f) > 1e-3f)
            {
                targetDb.Names[HashScale] = "Scale";
                SetProperty(ownerEntry, HashScale, GdbFieldType.Float, rawScale);
            }

            return;
        }

        // Case 2: Newly placed record (or record without an existing transform component in ownerView):
        uint newTransformHash = Engine_GameHash.Fnv1($"0x{recordHash:X8}_TransformComponent");
        uint newPosVecHash = Engine_GameHash.Fnv1($"0x{recordHash:X8}_Position");
        uint newRotVecHash = Engine_GameHash.Fnv1($"0x{recordHash:X8}_Rotation");

        var newPosEntry = GetOrCreateEntry(targetDb, newPosVecHash, 0x01);
        SetProperty(newPosEntry, GdbView.HashVecX, GdbFieldType.Float, rawX);
        SetProperty(newPosEntry, GdbView.HashVecY, GdbFieldType.Float, rawY);
        SetProperty(newPosEntry, GdbView.HashVecZ, GdbFieldType.Float, rawZ);

        var newRotEntry = GetOrCreateEntry(targetDb, newRotVecHash, 0x01);
        SetRotation(newRotEntry, asQuaternion: isFable3);

        var newTransformEntry = GetOrCreateEntry(targetDb, newTransformHash, 0x01);
        SetProperty(newTransformEntry, GdbView.HashParent, GdbFieldType.Reference, GdbHash.SimpleTransformComponent);
        SetProperty(newTransformEntry, GdbHash.Position, GdbFieldType.Reference, newPosVecHash);
        SetProperty(newTransformEntry, GdbHash.Rotation, GdbFieldType.Reference, newRotVecHash);
        if (statesScale || MathF.Abs(scale - 1f) > 1e-3f || newTransformEntry.Properties.Exists(p => p.NameHash == HashScale))
        {
            targetDb.Names[HashScale] = "Scale";
            SetProperty(newTransformEntry, HashScale, GdbFieldType.Float, rawScale);
        }

        var recordEntry = GetOrCreateEntry(targetDb, recordHash, 0x01);
        if (isNewPlacement)
        {
            // Copies share their original's name, and a database holds each name for one record only.
            targetDb.Aliases.RemoveAll(alias => alias.TargetEntryId == recordHash);
            targetDb.Names[recordHash] = $"{(string.IsNullOrEmpty(entityName) ? "Placed" : entityName)}_{recordHash:X8}";
        }
        if (parentHash != 0)
        {
            SetProperty(recordEntry, GdbView.HashParent, GdbFieldType.Reference, parentHash);
        }
        SetProperty(recordEntry, GdbHash.SimpleTransformComponent, GdbFieldType.Reference, newTransformHash);
        targetDb.Names[GdbHash.SimpleTransformComponent] = "SimpleTransformComponent";

        if (!string.IsNullOrWhiteSpace(modelPath))
        {
            string cleanModel = modelPath.Replace('\\', '/').TrimStart('/');
            if (cleanModel.StartsWith("game://", StringComparison.OrdinalIgnoreCase))
            {
                cleanModel = cleanModel["game://".Length..];
            }

            uint meshCompHash = Engine_GameHash.Fnv1($"0x{recordHash:X8}_StaticMeshComponent");
            uint modelFileHash = Engine_PropModelIndex.PathHash(cleanModel);
            var meshCompEntry = GetOrCreateEntry(targetDb, meshCompHash, 0x01);
            SetProperty(meshCompEntry, GdbView.HashParent, GdbFieldType.Reference, GdbHash.StaticMeshComponent);
            SetProperty(meshCompEntry, GdbHash.ModelFile, GdbFieldType.ResourceReference, modelFileHash);
            targetDb.Names[GdbHash.ModelFile] = "ModelFile";
            targetDb.Names[modelFileHash] = cleanModel;

            SetProperty(recordEntry, GdbHash.StaticMeshComponent, GdbFieldType.Reference, meshCompHash);
            targetDb.Names[GdbHash.StaticMeshComponent] = "StaticMeshComponent";

        }
    }

    internal static bool TryFindTransformHierarchy(
        GdbView view,
        int recordIndex,
        out uint transformOwnerHash,
        out int transformOwnerIndex,
        out uint posVecHash,
        out uint rotVecHash,
        out bool rotationIsScalarFloat)
    {
        transformOwnerHash = 0;
        transformOwnerIndex = -1;
        posVecHash = 0;
        rotVecHash = 0;
        rotationIsScalarFloat = false;

        foreach (uint compFieldHash in TransformComponentFieldHashes)
        {
            if (view.TryFindLocalRaw(recordIndex, compFieldHash, (int)GdbFieldType.Reference, out uint compHash, out _) &&
                view.TryLookup(compHash, out int compIndex) &&
                TryInspectTransformOwner(view, compIndex, out posVecHash, out rotVecHash, out rotationIsScalarFloat))
            {
                transformOwnerHash = compHash;
                transformOwnerIndex = compIndex;
                return true;
            }
        }

        if (TryInspectTransformOwner(view, recordIndex, out posVecHash, out rotVecHash, out rotationIsScalarFloat))
        {
            transformOwnerHash = view.RecordHash(recordIndex);
            transformOwnerIndex = recordIndex;
            return true;
        }

        foreach (var (_, fType, fRaw) in view.RawFields(recordIndex))
        {
            if (fType != GdbFieldType.Reference || fRaw == 0 ||
                !view.TryLookup(fRaw, out int compIndex) || compIndex == recordIndex)
            {
                continue;
            }

            if (TryInspectTransformOwner(view, compIndex, out posVecHash, out rotVecHash, out rotationIsScalarFloat))
            {
                transformOwnerHash = fRaw;
                transformOwnerIndex = compIndex;
                return true;
            }
        }

        return false;
    }

    private static bool TryInspectTransformOwner(
        GdbView view,
        int candidateIndex,
        out uint posVecHash,
        out uint rotVecHash,
        out bool rotationIsScalarFloat)
    {
        posVecHash = 0;
        rotVecHash = 0;
        rotationIsScalarFloat = false;

        if (!view.TryFindFieldOwner(candidateIndex, GdbHash.Position, (int)GdbFieldType.Reference, out GdbField posField, out int ownerIdx) ||
            posField.Raw == 0 ||
            !view.TryReadVec3Ref(posField.Raw, out _, out _, out _))
        {
            return false;
        }

        posVecHash = posField.Raw;
        if (view.TryFindLocalRaw(ownerIdx, GdbHash.Rotation, (int)GdbFieldType.Reference, out uint rHash, out _) &&
            rHash != 0 &&
            view.TryReadVec3Ref(rHash, out _, out _, out _))
        {
            rotVecHash = rHash;
        }
        else if (view.TryFindLocalRaw(ownerIdx, GdbHash.Rotation, (int)GdbFieldType.Float, out _, out _))
        {
            rotationIsScalarFloat = true;
        }

        return true;
    }

    private static GdbView? ResolveRecordView(uint recordHash, GdbView? baseLevelView, GdbMulti? supplementalMulti)
    {
        if (baseLevelView is not null && baseLevelView.TryLookup(recordHash, out _))
        {
            return baseLevelView;
        }

        if (supplementalMulti is not null && supplementalMulti.TryLookup(recordHash, out GdbCursor cursor) && cursor.Valid)
        {
            return cursor.View;
        }

        return baseLevelView;
    }

    private static GdbPatchEntry GetOrCreateEntry(GdbPatchDatabase db, uint id, byte schemaFlags)
    {
        GdbPatchEntry? existing = db.Entries.FirstOrDefault(e => e.Id == id);
        if (existing is not null)
        {
            if (existing.SchemaFlags == 0 && schemaFlags != 0)
            {
                existing.SchemaFlags = schemaFlags;
            }
            return existing;
        }

        var created = new GdbPatchEntry(id, schemaFlags != 0 ? schemaFlags : (byte)0x01);
        db.Entries.Add(created);
        return created;
    }

    private static void SetProperty(GdbPatchEntry entry, uint nameHash, GdbFieldType type, uint rawValue)
    {
        int idx = entry.Properties.FindIndex(p => p.NameHash == nameHash);
        if (idx >= 0)
        {
            entry.Properties[idx].Type = type;
            entry.Properties[idx].Value = rawValue;
        }
        else
        {
            entry.Properties.Add(new GdbPatchProperty(nameHash, type, rawValue));
        }
    }

    public static uint GenerateUniqueRecordHash(
        uint originalHash,
        string nodeName,
        IEnumerable<uint>? liveHashes = null,
        GdbSaveDocument? baseSaveDoc = null)
    {
        var existing = new HashSet<uint>();
        if (liveHashes is not null)
        {
            foreach (uint h in liveHashes)
            {
                existing.Add(h);
            }
        }
        if (baseSaveDoc is not null)
        {
            foreach (uint h in baseSaveDoc.EntriesByHash.Keys)
            {
                existing.Add(h);
            }
        }

        uint candidate;
        int attempts = 0;
        do
        {
            attempts++;
            candidate = Engine_GameHash.Fnv1($"{nodeName}_{originalHash:X8}_{Guid.NewGuid():N}");
            if (candidate == 0)
            {
                candidate = unchecked((uint)(0x90000000 + attempts));
            }
        }
        while (existing.Contains(candidate));

        return candidate;
    }

    private static void CollectSceneNodesRecursive(
        Node current,
        Dictionary<uint, Node3D> liveNodesByHash,
        Dictionary<string, Node3D> layerContainers,
        GdbSaveDocument? baseSaveDoc = null)
    {
        if (current is Node3D current3D)
        {
            if (current3D.HasMeta(LevelRecordMetadata.IsLayerContainerMeta) &&
                current3D.GetMeta(LevelRecordMetadata.IsLayerContainerMeta).AsBool() &&
                current3D.HasMeta(LevelRecordMetadata.LayerNameMeta))
            {
                string layerName = current3D.GetMeta(LevelRecordMetadata.LayerNameMeta).AsString();
                if (!string.IsNullOrEmpty(layerName) && !layerContainers.ContainsKey(layerName))
                {
                    layerContainers[layerName] = current3D;
                }
            }

            // An attached effect carries the hash of the record it belongs to (Engine_LevelFx): its name, layer
            // and place are the effect's, so it never speaks for the record and is no copy of it either.
            if (LevelRecordMetadata.IsRecordNode(current3D, out uint recordHash) && LevelRecordMetadata.SpeaksForRecord(current3D))
            {
                if (liveNodesByHash.TryGetValue(recordHash, out Node3D? originalNode) && !ReferenceEquals(originalNode, current3D))
                {
                    // Duplicated node (Ctrl+D) detected via hash collision with an existing live node:
                    uint newHash = GenerateUniqueRecordHash(recordHash, current3D.Name.ToString(), liveNodesByHash.Keys, baseSaveDoc);
                    current3D.SetMeta(LevelRecordMetadata.RecordHashMeta, (long)newHash);
                    current3D.SetMeta(LevelRecordMetadata.ParentHashMeta, (long)recordHash);
                    current3D.SetMeta(LevelRecordMetadata.IsNewPlacementMeta, true);
                    current3D.RemoveMeta(LevelRecordMetadata.BaseTransformMeta);
                    current3D.RemoveMeta(LevelRecordMetadata.EditedSinceBuildMeta);
                    current3D.RemoveMeta(LevelRecordMetadata.SavedStateMeta);

                    string modelPath = LevelRecordMetadata.FindModelPath(current3D);
                    if (string.IsNullOrEmpty(modelPath) && originalNode is not null)
                    {
                        modelPath = LevelRecordMetadata.FindModelPath(originalNode);
                    }
                    if (!string.IsNullOrEmpty(modelPath))
                    {
                        current3D.SetMeta(LevelRecordMetadata.ModelPathMeta, modelPath);
                    }

                    string rawName = StripHashSuffix(current3D.Name.ToString());
                    current3D.Name = $"{rawName} [0x{newHash:X8}]";

                    liveNodesByHash[newHash] = current3D;
                }
                else
                {
                    liveNodesByHash[recordHash] = current3D;
                }
            }
        }

        int childCount = current.GetChildCount();
        for (int i = 0; i < childCount; i++)
        {
            CollectSceneNodesRecursive(current.GetChild(i), liveNodesByHash, layerContainers, baseSaveDoc);
        }
    }

    private static void ResolveEffectiveNodeLayerAndState(
        Node3D recordNode,
        GdbSaveDocument baseSaveDoc,
        out string layerName,
        out string layerTag,
        out GdbSaveLoadState loadState)
    {
        layerName = recordNode.HasMeta(LevelRecordMetadata.LayerNameMeta)
            ? recordNode.GetMeta(LevelRecordMetadata.LayerNameMeta).AsString()
            : string.Empty;
        layerTag = recordNode.HasMeta(LevelRecordMetadata.LayerTagMeta)
            ? recordNode.GetMeta(LevelRecordMetadata.LayerTagMeta).AsString()
            : string.Empty;
        string rawLoad = recordNode.HasMeta(LevelRecordMetadata.LayerLoadStateMeta)
            ? recordNode.GetMeta(LevelRecordMetadata.LayerLoadStateMeta).AsString()
            : string.Empty;

        Node? walk = recordNode.GetParent();
        while (walk is not null)
        {
            if (walk.HasMeta(LevelRecordMetadata.IsLayerContainerMeta) &&
                walk.GetMeta(LevelRecordMetadata.IsLayerContainerMeta).AsBool() &&
                walk.HasMeta(LevelRecordMetadata.LayerNameMeta))
            {
                string parentLayerName = walk.GetMeta(LevelRecordMetadata.LayerNameMeta).AsString();
                if (!string.IsNullOrEmpty(parentLayerName) &&
                    !string.Equals(parentLayerName, layerName, StringComparison.OrdinalIgnoreCase))
                {
                    layerName = parentLayerName;
                    layerTag = walk.HasMeta(LevelRecordMetadata.LayerTagMeta)
                        ? walk.GetMeta(LevelRecordMetadata.LayerTagMeta).AsString()
                        : string.Empty;
                    rawLoad = walk.HasMeta(LevelRecordMetadata.LayerLoadStateMeta)
                        ? walk.GetMeta(LevelRecordMetadata.LayerLoadStateMeta).AsString()
                        : rawLoad;
                }
                break;
            }
            walk = walk.GetParent();
        }

        if (string.IsNullOrWhiteSpace(layerName))
        {
            layerName = "DefaultLayer";
        }

        if (string.IsNullOrWhiteSpace(layerTag))
        {
            GdbSaveLayer? existing = baseSaveDoc.FindLayer(layerName);
            layerTag = existing is not null && !string.IsNullOrEmpty(existing.LayerTag)
                ? existing.LayerTag
                : layerName.Equals("DefaultLayer", StringComparison.OrdinalIgnoreCase)
                    ? "id_5A4CBED4"
                    : $"id_{Engine_GameHash.Fnv1(layerName):X8}";
        }

        loadState = GdbSaveLoadStateExtensions.ParseLoadState(rawLoad);
    }

    private static GdbSaveLoadState DetermineLayerLoadState(
        string layerName,
        IReadOnlyDictionary<string, LevelSceneLayerSnapshot> layerSnapshots,
        GdbSaveDocument baseSaveDoc,
        SaveMapPatch savePatch)
    {
        SaveMapLayerPatch? patchLayer = savePatch.Layers.FirstOrDefault(
            l => string.Equals(l.LayerName, layerName, StringComparison.OrdinalIgnoreCase));
        if (patchLayer?.LoadOverride is { } overrideState && overrideState != GdbSaveLoadState.Unknown)
        {
            return overrideState;
        }

        if (layerSnapshots.TryGetValue(layerName, out LevelSceneLayerSnapshot? ls) &&
            ls.LoadState != GdbSaveLoadState.Unknown)
        {
            return ls.LoadState;
        }

        GdbSaveLayer? baseLayer = baseSaveDoc.FindLayer(layerName);
        return baseLayer?.LoadState ?? GdbSaveLoadState.AlwaysOn;
    }

    private static string StripHashSuffix(string nodeName)
    {
        int bracket = nodeName.LastIndexOf(" [0x", StringComparison.OrdinalIgnoreCase);
        return bracket > 0 ? nodeName[..bracket].Trim() : nodeName.Trim();
    }

    private static string NormalizeSubPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        string norm = path.Replace('\\', '/').TrimStart('/');
        if (norm.StartsWith("game://", StringComparison.OrdinalIgnoreCase))
        {
            norm = norm["game://".Length..];
        }
        if (norm.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
        {
            norm = norm["data/".Length..];
        }
        return norm;
    }

    private static GdbPatchDatabase ClonePatchDatabase(GdbPatchDatabase? source)
    {
        var clone = new GdbPatchDatabase();
        if (source is null)
        {
            return clone;
        }

        foreach (var kvp in source.Names)
        {
            clone.Names[kvp.Key] = kvp.Value;
        }
        clone.Aliases.AddRange(source.Aliases);

        foreach (GdbPatchEntry e in source.Entries)
        {
            var entry = new GdbPatchEntry(e.Id, e.SchemaFlags);
            foreach (GdbPatchProperty p in e.Properties)
            {
                entry.Properties.Add(new GdbPatchProperty(p.NameHash, p.Type, p.Value));
            }
            clone.Entries.Add(entry);
        }

        return clone;
    }
}
