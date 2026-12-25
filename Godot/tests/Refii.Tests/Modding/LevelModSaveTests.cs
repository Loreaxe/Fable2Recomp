namespace Refii.Tests.Modding;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using Refii.Assets.UI;
using Refii.Core;
using Refii.EditorTools;
using Refii.Gdb;
using Refii.Level;
using Refii.Mods;

/// <summary>
/// Saving a level into a mod over several editor sessions. Each session builds its scene the way the editor
/// does, from the game's data with the mod's own earlier edits, and must keep those edits.
/// </summary>
[TestSuite]
public class LevelModSaveTests
{
    private const uint Table = 0x20000001;
    private const uint Chair = 0x20000010;
    private const uint Lamp = 0x20000020;
    private const uint Archetype = 0x10000001;

    /// <summary>In the level's database but not in its layer map.</summary>
    private const uint Unlisted = 0x20000030;

    /// <summary>In the layer map, but its records are in the shared database.</summary>
    private const uint Shared = 0x20000040;

    private const string GdbPath = "worlds/test/room/room.gdb";
    private const string SavePath = "worlds/test/room/room.save";

    private const string SaveXml = """
        <?xml version="1.0" encoding="utf-8"?>
        <Save version="2">
          <Level name="Room" version="4">
            <id_921D05F7 name="DefaultLayer" load="AlwaysOn">
              <Entity name="Table_01">0x20000001</Entity>
              <Entity name="Lamp_01">0x20000020</Entity>
              <Entity name="PlayerStart_01">0x20000040</Entity>
            </id_921D05F7>
            <id_11223344 name="Quest" load="InitiallyOn">
              <Entity name="Chair_01">0x20000010</Entity>
              <Entity name="PlayerStart_01">0x20000040</Entity>
            </id_11223344>
          </Level>
        </Save>
        """;

    private string _directory = string.Empty;
    private readonly List<Node> _scenes = new();

    /// <summary>The game's layer map of the level; a test may state its own.</summary>
    private string _saveXml = SaveXml;

    /// <summary>Records the level shows as markers. With any, the level is built in the editor's groups:
    /// <c>Props/Layers</c> and <c>Markers/Layers</c>, each with containers only for the layers it uses.</summary>
    private readonly HashSet<uint> _markers = new();

    private string Package(string mod = "Mine") => Path.Combine(_directory, mod + ModWorkspace.PackageExtension);

    [BeforeTest]
    public void Before()
    {
        _directory = Path.Combine(Refii.Tests.TestTemp.Root, "level_mod_save_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _saveXml = SaveXml;
        _markers.Clear();
    }

    [AfterTest]
    public void After()
    {
        foreach (Node scene in _scenes)
        {
            scene.Free();
        }

        _scenes.Clear();
        Directory.Delete(_directory, true);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AnUntouchedLevelWritesNothing()
    {
        Node3D level = Open();
        LevelPatchCompileResult result = Save(level);
        AssertThat(result.NothingToSave).IsTrue();
        AssertThat(result.LayerMoveCount + result.RenameCount + result.DeletedRecordCount + result.NewPlacementCount).IsEqual(0);
        AssertThat(File.Exists(Package())).IsFalse();

        Move(level, Table, 5f);
        Save(level);
        byte[] before = File.ReadAllBytes(Package());
        AssertThat(Save(Open("Mine")).NothingToSave).IsTrue();
        AssertThat(File.ReadAllBytes(Package())).IsEqual(before);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void TwoSessionsWithTwoPropsKeepBoth()
    {
        Node3D first = Open();
        Move(first, Table, 5f);
        AssertThat(Save(first).ModifiedTransformCount).IsEqual(1);

        Node3D second = Open("Mine");
        Move(second, Chair, 7f);
        AssertThat(Save(second).ModifiedTransformCount).IsEqual(1);

        Node3D third = Open("Mine");
        AssertThat(Moved(third, Table)).IsEqualApprox(5f, 0.001f);
        AssertThat(Moved(third, Chair)).IsEqualApprox(7f, 0.001f);
        AssertThat(Moved(third, Lamp)).IsEqualApprox(0f, 0.001f);

        // Put back by hand, the table is the game's again and the chair still the mod's.
        Move(third, Table, -5f);
        AssertThat(Save(third).RevertedCount).IsEqual(1);
        Node3D fourth = Open("Mine");
        AssertThat(Moved(fourth, Table)).IsEqualApprox(0f, 0.001f);
        AssertThat(Moved(fourth, Chair)).IsEqualApprox(7f, 0.001f);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ADeletionIsKeptByAnUnrelatedSaveAndCanBeTakenBack()
    {
        Node3D first = Open();
        Node deleted = Find(first, Chair);
        deleted.GetParent().RemoveChild(deleted);
        _scenes.Add(deleted);
        AssertThat(Save(first).DeletedRecordCount).IsEqual(1);

        Node3D second = Open("Mine");
        Move(second, Table, 5f);
        AssertThat(Save(second).DeletedRecordCount).IsEqual(0);
        AssertThat(Held().Save!.RemovedEntities.Contains(Chair)).IsTrue();
        AssertThat(LevelRecordMetadata.IsAbyssCulled(Find(Open("Mine"), Chair))).IsTrue();

        Node3D third = Open("Mine");
        LevelRecordMetadata.ApplyRegionTransform(Find(third, Chair), Original(Chair), third);
        Save(third);
        AssertThat(Held().Save).IsNull();
        Node3D fourth = Open("Mine");
        AssertThat(Moved(fourth, Chair)).IsEqualApprox(0f, 0.001f);
        AssertThat(LevelRecordMetadata.GetLayerName(Find(fourth, Chair))).IsEqual("Quest");
        AssertThat(Moved(fourth, Table)).IsEqualApprox(5f, 0.001f);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ALayerChangeIsKeptAndShown()
    {
        Node3D first = Open();
        SetLayer(first, Table, "Quest", GdbSaveLoadState.InitiallyOn);
        LevelPatchCompileResult moved = Save(first);
        AssertThat(moved.LayerMoveCount).IsEqual(1);
        AssertThat(moved.Describe()).Contains("1 moved to another layer");
        // The layer's own tag, which the game's file need not derive from the name.
        AssertThat(Held().Save!.Layers.Single().LayerTag).IsEqual("id_11223344");

        Node3D second = Open("Mine");
        Move(second, Lamp, 3f);
        Find(second, Lamp).SetMeta(LevelRecordMetadata.EntityNameMeta, "Lamp_New");
        LevelPatchCompileResult renamed = Save(second);
        AssertThat(renamed.LayerMoveCount).IsEqual(0);
        AssertThat(renamed.RenameCount).IsEqual(1);
        AssertThat(renamed.Describe()).Contains("1 renamed");

        Node3D third = Open("Mine");
        AssertThat(LevelRecordMetadata.GetLayerName(Find(third, Table))).IsEqual("Quest");
        AssertThat(LevelRecordMetadata.GetEntityName(Find(third, Table))).IsEqual("Table_01");
        AssertThat(LevelRecordMetadata.GetEntityName(Find(third, Lamp))).IsEqual("Lamp_New");

        // Other edits of the same objects, saved more than once, leave both as they are.
        Move(third, Table, 1f);
        Move(third, Lamp, 1f);
        Save(third);
        Move(third, Table, 1f);
        Save(third);
        third = Open("Mine");
        AssertThat(LevelRecordMetadata.GetLayerName(Find(third, Table))).IsEqual("Quest");
        AssertThat(LevelRecordMetadata.GetEntityName(Find(third, Lamp))).IsEqual("Lamp_New");

        SetLayer(third, Table, "DefaultLayer", GdbSaveLoadState.AlwaysOn);
        Find(third, Lamp).SetMeta(LevelRecordMetadata.EntityNameMeta, "Lamp_01");
        Save(third);
        AssertThat(Held().Save).IsNull();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ACopyIsKeptAndItsDeletionLeavesNothing()
    {
        Node3D first = Open();
        Node3D original = Find(first, Table);
        var copy = (Node3D)original.Duplicate();
        original.GetParent().AddChild(copy);
        copy.Position += new Vector3(2f, 0f, 0f);
        AssertThat(Save(first).NewPlacementCount).IsEqual(1);
        uint added = LevelRecordMetadata.GetRecordHash(copy);
        AssertThat(added).IsNotEqual(Table);
        AssertThat(Save(first).NothingToSave).IsTrue();

        Node3D second = Open("Mine");
        Move(second, Lamp, 3f);
        Save(second);
        Node3D third = Open("Mine");
        Node3D kept = Find(third, added);
        AssertThat(LevelRecordMetadata.GetParentHash(kept)).IsEqual(Table);

        kept.GetParent().RemoveChild(kept);
        _scenes.Add(kept);
        AssertThat(Save(third).DeletedRecordCount).IsEqual(1);
        AssertThat(Held().Save).IsNull();
        AssertThat(Held().Level!.Entries.Any(e => e.Id == added)).IsFalse();
        AssertThat(Moved(Open("Mine"), Lamp)).IsEqualApprox(3f, 0.001f);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AnEffectNeverSpeaksForItsRecord()
    {
        // The lamp is drawn by its effect alone, which has the lamp's record and a name and place of its own.
        Node3D level = Open(string.Empty, effectOnly: Lamp);
        AssertThat(Save(level).NothingToSave).IsTrue();
        Move(level, Table, 5f);
        LevelPatchCompileResult result = Save(level);
        AssertThat(result.Describe()).IsEqual("1 moved, 0 added, 0 removed");
        AssertThat(Held().Save).IsNull();

        // A deleted prop is deleted although its effect is left behind.
        Node3D table = Find(level, Table);
        table.GetParent().RemoveChild(table);
        _scenes.Add(table);
        AssertThat(Save(level).DeletedRecordCount).IsEqual(1);
        AssertThat(Held().Save!.RemovedEntities.Single()).IsEqual(Table);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AnotherModsEditIsNotTakenOver()
    {
        Node3D theirs = Open();
        Move(theirs, Table, 5f);
        Save(theirs, "Below");

        // Built with the mod below: what it moved is untouched here, and moving it back is an edit of its own.
        Node3D mine = Open("Below");
        AssertThat(Save(mine, "Mine", "Below").NothingToSave).IsTrue();
        Move(mine, Table, -5f);
        AssertThat(Save(mine, "Mine", "Below").ModifiedTransformCount).IsEqual(1);
        AssertThat(Moved(Open("Below", "Mine"), Table)).IsEqualApprox(0f, 0.001f);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void NamesAnEarlierVersionWroteAreReportedAndLeft()
    {
        var damaged = new SaveMapPatch();
        damaged.UpsertEntity("DefaultLayer", Chair, "Fx_0BADF00D_3");
        F2ModPackage.Create(
            Package(), new ModMetadata { Title = "Mine" }, new[] { (SavePath + ".tu", damaged.SerializeToUtf8()) }, out _);

        Node3D level = Open("Mine");
        LevelPatchCompileResult untouched = Save(level);
        AssertThat(untouched.NothingToSave).IsTrue();
        AssertThat(untouched.EffectNamedEntityCount).IsEqual(1);

        Move(level, Table, 5f);
        AssertThat(Save(level).EffectNamedEntityCount).IsEqual(1);
        AssertThat(Held().Save!.SerializeToXml()).IsEqual(damaged.SerializeToXml());
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AFileThatDoesNotReadIsNotReplaced()
    {
        F2ModPackage.Create(
            Package(), new ModMetadata { Title = "Mine" }, new[] { (SavePath + ".tu", new byte[] { 1, 2, 3 }) }, out _);
        byte[] before = File.ReadAllBytes(Package());
        Node3D level = Open();
        Move(level, Table, 5f);
        AssertThat(TrySave(level, "Mine", out _, out string error)).IsFalse();
        AssertThat(error).Contains(SavePath);
        AssertThat(File.ReadAllBytes(Package())).IsEqual(before);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void RepeatedSavesDoNotGrowTheFile()
    {
        Node3D level = Open();
        Move(level, Table, 1f);
        Save(level);
        long size = new FileInfo(Package()).Length;
        for (int i = 0; i < 5; i++)
        {
            Move(level, Table, 1f);
            AssertThat(Save(level).NothingToSave).IsFalse();
        }

        AssertThat(new FileInfo(Package()).Length).IsEqual(size);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void Fable3PlacesWithAQuaternion()
    {
        Engine_Title before = Engine_Title.Active;
        Engine_Title.Active = Engine_Title.Fable3;
        try
        {
            Node3D level = Open();
            Node3D table = Find(level, Table);
            var turned = new Transform3D(
                table.Transform.Basis * new Basis(new Vector3(1f, 2f, 3f).Normalized(), 1.1f), new Vector3(4f, 5f, 6f));
            table.Transform = turned;
            Node3D copy = (Node3D)Find(level, Chair).Duplicate();
            Find(level, Chair).GetParent().AddChild(copy);
            copy.Transform = turned;
            Save(level);

            Node3D again = Open("Mine");
            foreach (uint record in new[] { Table, LevelRecordMetadata.GetRecordHash(copy) })
            {
                AssertThat(GdbTransformMath.AreTransformsEquivalent(Find(again, record).Transform, turned)).IsTrue();
            }
        }
        finally
        {
            Engine_Title.Active = before;
        }
    }

    [TestCase]
    public void AModThatCameWithTheAppIsRefused()
    {
        string? before = EditorModValueService.ModsRootOverride;
        EditorModValueService.ModsRootOverride = _directory;
        try
        {
            F2ModPackage.Create(Package("Shipped"), new ModMetadata { Title = "Shipped" }, Array.Empty<(string, byte[])>(), out _);
            F2ModPackage.Create(Package(), new ModMetadata { Title = "Mine" }, Array.Empty<(string, byte[])>(), out _);
            Directory.CreateDirectory(Path.Combine(_directory, ".bundled"));
            File.WriteAllText(Path.Combine(_directory, ".bundled", "Shipped.sha256"), "aa\nbb\n");

            AssertThat(EditorModValueService.CanSaveInto("Mine", out _)).IsTrue();
            AssertThat(EditorModValueService.CanSaveInto(string.Empty, out _)).IsFalse();
            AssertThat(EditorModValueService.CanSaveInto("Shipped", out string error)).IsFalse();
            AssertThat(error).Contains("your own mod");
            AssertThat(EditorModValueService.AddOrUpdateComponentProperty(
                Table, "Any", GdbFieldType.Float, "1", "Shipped", out error)).IsFalse();
            AssertThat(error).Contains("your own mod");
        }
        finally
        {
            EditorModValueService.ModsRootOverride = before;
        }
    }

    [TestCase]
    public void ATinyObjectIsNoDeletion()
    {
        AssertThat(LevelRecordMetadata.IsAbyssCulled(new Transform3D(Basis.FromScale(Vector3.One * 0.005f), Vector3.Zero))).IsFalse();
        AssertThat(LevelRecordMetadata.IsAbyssCulled(new Transform3D(Basis.FromScale(Vector3.Zero), Vector3.Zero))).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ADeletedObjectThatCameBackAndMovedHasItsSize()
    {
        // Taken back in the same session, as undo does.
        Node3D first = Open();
        Node3D chair = Find(first, Chair);
        Node layer = chair.GetParent();
        layer.RemoveChild(chair);
        AssertThat(Save(first).DeletedRecordCount).IsEqual(1);
        AssertThat(HeldScale(Chair)!.Value).IsEqual(0f);
        layer.AddChild(chair);
        chair.Position += new Vector3(4f, 0f, 0f);
        Save(first);
        AssertThat(HeldScale(Chair) ?? 1f).IsEqual(1f);
        AssertThat(Moved(Open("Mine"), Chair)).IsEqualApprox(4f, 0.001f);
        AssertThat(Held().Save).IsNull();

        // Restored in a later session, as the Restore button does.
        Node3D second = Open("Mine");
        chair = Find(second, Chair);
        chair.GetParent().RemoveChild(chair);
        _scenes.Add(chair);
        Save(second);
        Node3D third = Open("Mine");
        chair = Find(third, Chair);
        LevelRecordMetadata.ApplyRegionTransform(chair, Original(Chair), third);
        chair.SetMeta(LevelRecordMetadata.EditedSinceBuildMeta, true);
        chair.Position += new Vector3(6f, 0f, 0f);
        Save(third);
        AssertThat(HeldScale(Chair) ?? 1f).IsEqual(1f);
        AssertThat(Moved(Open("Mine"), Chair)).IsEqualApprox(6f, 0.001f);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AnEarlierSizeDoesNotOutliveTheNextEdit()
    {
        Node3D first = Open();
        Find(first, Table).Scale *= 1.25f;
        Save(first);
        AssertThat(HeldScale(Table)!.Value).IsEqualApprox(1.25f, 0.001f);
        Move(first, Lamp, 1f);
        Save(first);
        AssertThat(HeldScale(Lamp)).IsNull();

        Node3D second = Open("Mine");
        Find(second, Table).Scale /= 1.25f;
        Move(second, Table, 2f);
        Save(second);
        AssertThat(Find(Open("Mine"), Table).Basis.X.Length()).IsEqualApprox(1f, 0.001f);
        AssertThat(Moved(Open("Mine"), Table)).IsEqualApprox(2f, 0.001f);

        // The size of a mod below is overridden too.
        Find(second, Table).Scale *= 1.5f;
        Save(second, "Below");
        Node3D over = Open("Below");
        Find(over, Table).Scale /= 1.5f;
        Move(over, Table, 1f);
        Save(over, "Over", "Below");
        AssertThat(Find(Open("Below", "Over"), Table).Basis.X.Length()).IsEqualApprox(1f, 0.001f);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void SeveralCopiesOfOneObjectAreSaved()
    {
        Node3D first = Open();
        Copy(first, Table, 2f);
        Copy(first, Table, 4f);
        Move(first, Lamp, 3f);
        LevelPatchCompileResult result = Save(first);
        AssertThat(result.NewPlacementCount).IsEqual(2);
        AssertThat(string.Concat(result.Notes)).Contains("missing when the level is opened again");

        Node3D second = Open("Mine");
        Copy(second, Table, 6f);
        AssertThat(Save(second).NewPlacementCount).IsEqual(1);
        AssertThat(Held().Save!.Layers.Sum(l => l.UpsertedEntities.Count)).IsEqual(3);
        AssertThat(Moved(Open("Mine"), Lamp)).IsEqualApprox(3f, 0.001f);

        // The original keeps its name to itself.
        uint name = Engine_GameHash.Fnv1("Table_01");
        AssertThat(Held().Level!.Aliases.Any(a => a.AliasHash == name)).IsFalse();
    }

    [TestCase]
    public void ADatabaseThatCannotBeWrittenIsAnError()
    {
        var result = new LevelPatchCompileResult { LevelGdbSubPath = GdbPath, LevelSaveSubPath = SavePath };
        Entry(result.LevelGdbPatch, Table);
        Entry(result.LevelGdbPatch, Chair);
        result.LevelGdbPatch.Names[Table] = "Same";
        result.LevelGdbPatch.Names[Chair] = "Same";
        AssertThat(LevelGdbPatchCompiler.WriteCompileResultToModPackage(
            Package(), result, out string error, new LevelModPatches())).IsFalse();
        AssertThat(error).Contains("names two entries");
        AssertThat(File.Exists(Package())).IsFalse();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AnObjectOfTheSharedDatabaseStaysWhereItWasMoved()
    {
        Node3D Build(params string[] mods)
        {
            (byte[] gdb, GdbSaveDocument save) = Files(mods);
            byte[] saveBytes = SaveMapCompositor.SerializeSaveDocumentBytes(save);
            byte[]? Read(string path) => path switch
            {
                GdbPath => gdb,
                SavePath => saveBytes,
                "globals/globals.gdb" => SharedGdb(),
                _ => null,
            };

            var level = new LevelEntry { Name = "Room", LevelPath = "worlds/test/room", MainEhfPath = "worlds/test/room/room.ehf" };
            Node3D markers = Engine_LevelMarkers.Build(level, Read, null, out _)!;
            _scenes.Add(markers);
            markers.SetMeta(LevelRecordMetadata.LevelGdbPathMeta, GdbPath);
            markers.SetMeta(LevelRecordMetadata.LevelSavePathMeta, SavePath);
            LevelRecordMetadata.WriteHashes(
                markers, LevelRecordMetadata.SpawnedRecordHashesMeta, LevelRecordMetadata.CollectPresentRecordHashes(markers));
            return markers;
        }

        Node3D first = Build();
        Transform3D original = Find(first, Shared).Transform;
        // The layer map names it twice; it is drawn in the layer a save compares it with.
        AssertThat(LevelRecordMetadata.GetLayerName(Find(first, Shared))).IsEqual("Quest");
        AssertThat(Save(first).NothingToSave).IsTrue();
        Find(first, Shared).RotateY(0.8f);
        Move(first, Shared, 5f);
        Transform3D moved = Find(first, Shared).Transform;
        AssertThat(Save(first).Describe()).IsEqual("1 moved, 0 added, 0 removed");
        AssertThat(Save(first).NothingToSave).IsTrue();
        AssertThat(Held().Save).IsNull();
        AssertThat(Held().Globals).IsNull();

        Node3D second = Build("Mine");
        AssertThat(GdbTransformMath.AreTransformsEquivalent(Find(second, Shared).Transform, moved)).IsTrue();
        AssertThat(Save(second).NothingToSave).IsTrue();

        Find(second, Shared).Transform = original;
        AssertThat(Save(second).RevertedCount).IsEqual(1);
        AssertThat(Held().Level).IsNull();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AnObjectOutsideTheLayerMapLeavesALayerAgain()
    {
        string home = Engine_LevelProps.UnassignedLayerName;
        Node3D first = Open();
        SetLayer(first, Unlisted, "Quest", GdbSaveLoadState.InitiallyOn);
        AssertThat(Save(first).LayerMoveCount).IsEqual(1);
        Move(first, Unlisted, 1f);
        Save(first);
        AssertThat(Held().Save!.Layers.Single().UpsertedEntities.Single().RecordHash).IsEqual(Unlisted);
        SetLayer(first, Unlisted, home, GdbSaveLoadState.AlwaysOn);
        AssertThat(Save(first).NothingToSave).IsFalse();
        AssertThat(Held().Save).IsNull();

        // The same over two sessions, with a new name in between.
        SetLayer(first, Unlisted, "Quest", GdbSaveLoadState.InitiallyOn);
        Save(first);
        Node3D second = Open("Mine");
        AssertThat(LevelRecordMetadata.GetLayerName(Find(second, Unlisted))).IsEqual("Quest");
        Find(second, Unlisted).SetMeta(LevelRecordMetadata.EntityNameMeta, "Renamed");
        AssertThat(Save(second).RenameCount).IsEqual(1);
        Node3D third = Open("Mine");
        AssertThat(LevelRecordMetadata.GetEntityName(Find(third, Unlisted))).IsEqual("Renamed");
        SetLayer(third, Unlisted, home, GdbSaveLoadState.AlwaysOn);
        Save(third);
        AssertThat(Held().Save).IsNull();

        // Without a layer there is no place for a name, and the user is told.
        Node3D fourth = Open("Mine");
        Find(fourth, Unlisted).SetMeta(LevelRecordMetadata.EntityNameMeta, "Lost");
        AssertThat(string.Concat(Save(fourth).Notes)).Contains("Move them into a layer");
        AssertThat(Held().Save).IsNull();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AModLoadedLaterThatEditsTheSameObjectIsNamed()
    {
        Node3D theirs = Open();
        Move(theirs, Table, 5f);
        Save(theirs, "Above");
        (byte[] gdb, GdbSaveDocument save) = Files();
        List<(string Mod, int Records)> Overriding(params uint[] edited) => LevelGdbPatchCompiler.FindOverridingMods(
            GdbPath, gdb, SavePath, save, new[] { Overlay("Above") }, edited, null);
        AssertThat(Overriding(Chair).Count).IsEqual(0);
        AssertThat(Overriding(Chair, Table).Single()).IsEqual(("Above", 1));
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AfterAChangeOfTheActiveModOnlyNewEditsGoIntoIt()
    {
        Node3D level = Open();
        Move(level, Table, 5f);
        level.GetNode("Quest").SetMeta(LevelRecordMetadata.LayerLoadStateMeta, "InitiallyOff");
        Find(level, Chair).SetMeta(LevelRecordMetadata.LayerLoadStateMeta, "InitiallyOff");
        SetLayer(level, Lamp, "Quest", GdbSaveLoadState.InitiallyOff);
        Copy(level, Chair, 2f);
        Save(level);
        byte[] mine = File.ReadAllBytes(Package());

        LevelPatchCompileResult untouched = Save(level, "Other", "Mine");
        AssertThat(untouched.NothingToSave).IsTrue();
        AssertThat(string.Concat(untouched.Notes)).Contains("'Mine'");

        Move(level, Chair, 3f);
        LevelPatchCompileResult result = Save(level, "Other", "Mine");
        AssertThat(result.Describe()).IsEqual("1 moved, 0 added, 0 removed");
        AssertThat(File.ReadAllBytes(Package())).IsEqual(mine);

        Node3D again = Open("Mine", "Other");
        AssertThat(Moved(again, Table)).IsEqualApprox(5f, 0.001f);
        AssertThat(Moved(again, Chair)).IsEqualApprox(3f, 0.001f);
        AssertThat(LevelRecordMetadata.GetLayerName(Find(again, Lamp))).IsEqual("Quest");

        // Back in the first mod, its own edits are still there and can go on.
        Move(level, Table, 1f);
        Save(level);
        AssertThat(Moved(Open("Mine"), Table)).IsEqualApprox(6f, 0.001f);
        AssertThat(Moved(Open("Mine"), Chair)).IsEqualApprox(0f, 0.001f);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void MovingWhatTheModHoldsAsDeletedBringsItBackAtOnce()
    {
        Node3D first = Open();
        Node3D chair = Find(first, Chair);
        chair.GetParent().RemoveChild(chair);
        _scenes.Add(chair);
        Save(first);

        // The level was built without the mod, so the chair still stands in it.
        Node3D level = Open();
        AssertThat(Save(level).NothingToSave).IsTrue();
        Move(level, Chair, 4f);
        Save(level);
        AssertThat(Held().Save).IsNull();
        AssertThat(HeldScale(Chair) ?? 1f).IsEqual(1f);
        AssertThat(Moved(Open("Mine"), Chair)).IsEqualApprox(4f, 0.001f);
    }

    private const string LayeredSaveXml = """
        <?xml version="1.0" encoding="utf-8"?>
        <Save version="2">
          <Level name="Room" version="4">
            <id_921D05F7 name="DefaultLayer" load="AlwaysOn">
              <Entity name="Table_01">0x20000001</Entity>
              <Entity name="Lamp_01">0x20000020</Entity>
            </id_921D05F7>
            <id_11223344 name="Quest" load="InitiallyOff">
              <Entity name="Chair_01">0x20000010</Entity>
            </id_11223344>
            <id_55667788 name="Later" load="InitiallyOn">
            </id_55667788>
          </Level>
        </Save>
        """;

    /// <summary>Name, layer and load state of every record the level shows.</summary>
    private static Dictionary<uint, string> Layering(Node3D level)
    {
        var shown = new Dictionary<uint, string>();
        void Walk(Node node)
        {
            if (LevelRecordMetadata.GetRecordHash(node) is var record && record != 0 &&
                LevelRecordMetadata.SpeaksForRecord(node) && !LevelRecordMetadata.IsAbyssCulled(node))
            {
                Node container = node.GetParent();
                shown[record] =
                    $"{LevelRecordMetadata.GetEntityName(node)} in {LevelRecordMetadata.GetLayerName(node)} " +
                    $"({LevelRecordMetadata.GetLoadState(node)}), container {LevelRecordMetadata.GetLayerName(container)} " +
                    $"({LevelRecordMetadata.GetLoadState(container)}) of {container.GetParent().GetParent().Name}";
            }

            foreach (Node child in node.GetChildren())
            {
                Walk(child);
            }
        }

        Walk(level);
        return shown;
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AMarkerMovedIntoALayerOnlyPropsUseKeepsThatLayersState()
    {
        _saveXml = LayeredSaveXml;
        _markers.Add(Lamp);
        Node3D first = Open();
        AssertThat(first.GetNodeOrNull("Props/Layers/Quest")).IsNotNull();
        AssertThat(first.GetNodeOrNull("Markers/Layers/Quest")).IsNull();

        // The marker goes under a container of its own kind, which the layer does not have there yet.
        LevelNodeGdbInspectorCard.MoveRecordNodeToLayer(Find(first, Lamp), first, "Quest", Data().Save);
        Node3D made = first.GetNode<Node3D>("Markers/Layers/Quest");
        AssertThat(Find(first, Lamp).GetParent()).IsSame(made);
        AssertThat(LevelRecordMetadata.GetLoadState(made)).IsEqual(GdbSaveLoadState.InitiallyOff);
        AssertThat(made.GetMeta(LevelRecordMetadata.LayerTagMeta).AsString()).IsEqual("id_11223344");
        AssertThat(LevelRecordMetadata.GetLoadState(Find(first, Lamp))).IsEqual(GdbSaveLoadState.InitiallyOff);

        LevelPatchCompileResult saved = Save(first);
        AssertThat(saved.LayerMoveCount).IsEqual(1);
        AssertThat(saved.LayerStateOverrideCount).IsEqual(0);
        SaveMapLayerPatch held = Held().Save!.Layers.Single();
        AssertThat(held.LayerName).IsEqual("Quest");
        AssertThat(held.LayerTag).IsEqual("id_11223344");
        AssertThat(held.LoadOverride).IsNull();
        AssertThat(held.UpsertedEntities.Select(e => e.RecordHash)).ContainsExactly(Lamp);

        Node3D second = Open("Mine");
        AssertThat(Layering(second)).IsEqual(Layering(first));
        AssertThat(Layering(second)[Lamp]).IsEqual("Lamp_01 in Quest (InitiallyOff), container Quest (InitiallyOff) of Markers");
        AssertThat(Data("Mine").Save.Layers.Select(l => l.LayerName)).ContainsExactly("DefaultLayer", "Quest", "Later");
        AssertThat(Save(second).NothingToSave).IsTrue();

        // A layer nothing in the level shows is in the game's layer map all the same; only one that is in
        // neither is new, and on at all times.
        LevelNodeGdbInspectorCard.MoveRecordNodeToLayer(Find(second, Lamp), second, "Later", Data("Mine").Save);
        LevelNodeGdbInspectorCard.MoveRecordNodeToLayer(Find(second, Chair), second, "Mine_New", Data("Mine").Save);
        AssertThat(LevelRecordMetadata.GetLoadState(second.GetNode("Markers/Layers/Later"))).IsEqual(GdbSaveLoadState.InitiallyOn);
        AssertThat(second.GetNode("Markers/Layers/Later").GetMeta(LevelRecordMetadata.LayerTagMeta).AsString()).IsEqual("id_55667788");
        AssertThat(LevelRecordMetadata.GetLoadState(second.GetNode("Props/Layers/Mine_New"))).IsEqual(GdbSaveLoadState.AlwaysOn);
        AssertThat(Save(second).LayerStateOverrideCount).IsEqual(0);
        AssertThat(Held().Save!.Layers.Select(l => l.LayerName).OrderBy(n => n, StringComparer.Ordinal))
            .ContainsExactly("Later", "Mine_New");
        AssertThat(Held().Save!.Layers.TrueForAll(l => l.LoadOverride is null)).IsTrue();

        Node3D third = Open("Mine");
        AssertThat(Layering(third)).IsEqual(Layering(second));
        AssertThat(Layering(third)[Lamp]).IsEqual("Lamp_01 in Later (InitiallyOn), container Later (InitiallyOn) of Markers");
        AssertThat(Layering(third)[Chair]).IsEqual("Chair_01 in Mine_New (AlwaysOn), container Mine_New (AlwaysOn) of Props");

        // A state the user gave the layer since the level was built holds for the new part of it as well.
        LevelNodeGdbInspectorCard.ApplyLayerContainerLoadState(
            third.GetNode<Node3D>("Markers/Layers/Later"), "Later", GdbSaveLoadState.InitiallyOff);
        LevelNodeGdbInspectorCard.MoveRecordNodeToLayer(Find(third, Table), third, "Later", Data("Mine").Save);
        AssertThat(LevelRecordMetadata.GetLoadState(third.GetNode("Props/Layers/Later"))).IsEqual(GdbSaveLoadState.InitiallyOff);
        AssertThat(Save(third).LayerStateOverrideCount).IsEqual(1);
        AssertThat(Held().Save!.Layers.Select(l => l.LayerName).OrderBy(n => n, StringComparer.Ordinal))
            .ContainsExactly("Later", "Mine_New");
        Node3D fourth = Open("Mine");
        AssertThat(Layering(fourth)).IsEqual(Layering(third));
        AssertThat(Layering(fourth)[Table]).IsEqual("Table_01 in Later (InitiallyOff), container Later (InitiallyOff) of Props");
    }

    /// <summary>A database with one record that its alias table names <paramref name="name"/>.</summary>
    private static byte[] NamedGdb(uint record, string name, float at)
    {
        var db = new GdbPatchDatabase();
        Entry(db, record).Properties.Add(new GdbPatchProperty(HashScaleOf, GdbFieldType.Float, BitConverter.SingleToUInt32Bits(at)));
        db.Names[record] = name;
        return GdbWriter.Serialize(db);
    }

    private const uint HashScaleOf = LevelGdbPatchCompiler.HashScale;

    [TestCase]
    public void TwoGameRecordsOfOneNameGoIntoOnePatch()
    {
        // Each of the game's databases holds a name once, but two of them may give it to different records.
        const uint first = 0x30000001, second = 0x30000002, third = 0x30000003;
        const string name = "PhysicsSimpleScaledComponent";
        uint nameHash = Engine_GameHash.Fnv1(name);
        GdbMulti game = GdbMulti.Build(new[] { NamedGdb(second, name, 1f), NamedGdb(first, name, 2f), NamedGdb(third, "Other", 3f) });
        AssertThat(game.NameOf(first)).IsEqual(name);
        AssertThat(game.NameOf(second)).IsEqual(name);
        AssertThat(game.TryLookup(nameHash, out GdbCursor found) && found.View.RecordHash(found.Record) == second).IsTrue();

        GdbPatchDatabase Patch(params uint[] records)
        {
            var patch = new GdbPatchDatabase();
            foreach (uint record in records)
            {
                Entry(patch, record).Properties.Add(
                    new GdbPatchProperty(HashScaleOf, GdbFieldType.Float, BitConverter.SingleToUInt32Bits(5f)));
            }

            return patch;
        }

        // One alone keeps the name, as before.
        AssertThat(GdbView.TryParse(
            GdbWriter.Serialize(GdbPatchBuilder.SynthesizeCompleteDatabase(Patch(first), game)), out GdbView one, out _)).IsTrue();
        AssertThat(one.AliasPairs()).ContainsExactly((nameHash, first));

        // Both: the name stays with the record the game finds by it, whatever the order, and both are written.
        foreach (uint[] order in new[] { new[] { first, second, third }, new[] { third, second, first } })
        {
            byte[] written = GdbWriter.Serialize(GdbPatchBuilder.SynthesizeCompleteDatabase(Patch(order), game));
            AssertThat(GdbView.TryParse(written, out GdbView both, out _)).IsTrue();
            AssertThat(both.RecordCount).IsEqual(3);
            AssertThat(both.AliasPairs().OrderBy(a => a.Target))
                .ContainsExactly((nameHash, second), (Engine_GameHash.Fnv1("Other"), third));
            foreach (uint record in order)
            {
                AssertThat(both.TryLookup(record, out int index) &&
                    both.TryFindLocalRaw(index, HashScaleOf, (int)GdbFieldType.Float, out uint raw, out _) &&
                    BitConverter.UInt32BitsToSingle(raw) == 5f).IsTrue();
            }
        }

        // A name the patch itself gives one of its entries is the patch's: no game record takes it too.
        GdbPatchDatabase own = Patch(first, third);
        own.Names[third] = name;
        AssertThat(GdbView.TryParse(
            GdbWriter.Serialize(GdbPatchBuilder.SynthesizeCompleteDatabase(own, game)), out GdbView named, out _)).IsTrue();
        AssertThat(named.AliasPairs()).ContainsExactly((nameHash, third));
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ASaveTheGameCannotLoadIsReported()
    {
        Node3D first = Open();
        Move(first, Table, 5f);
        Save(first, "Low");
        Node3D second = Open("Low");
        Move(second, Chair, 7f);
        Save(second, "Mine", "Low");

        // What the mount would write for the level from both, and from none.
        ModOverlay[] both = { Overlay("Low"), Overlay("Mine") };
        AssertThat(LevelGdbPatchCompiler.CheckLevelCombines(GdbPath, BaseGdb(), both)).IsEmpty();
        AssertThat(GdbPatchCompositor.ComposeLevelPatch(GdbPath, BaseGdb(), both)).IsNotNull();
        AssertThat(GdbPatchCompositor.ComposeLevelPatch(GdbPath, BaseGdb(), Array.Empty<ModOverlay>())).IsNull();
        AssertThat(LevelGdbPatchCompiler.CheckLevelCombines(GdbPath, BaseGdb(), Array.Empty<ModOverlay>())).IsEmpty();
        Node3D third = Open("Low", "Mine");
        AssertThat(Moved(third, Table)).IsEqualApprox(5f, 0.001f);
        AssertThat(Moved(third, Chair)).IsEqualApprox(7f, 0.001f);

        // Where the writer refuses the combined patch, the save has still written its file, and says so.
        string refused = LevelGdbPatchCompiler.CheckLevelCombines(
            "game://data/" + GdbPath,
            both,
            () =>
            {
                var twice = new GdbPatchDatabase { Aliases = { (1u, Table), (1u, Chair) } };
                Entry(twice, Table);
                Entry(twice, Chair);
                return GdbWriter.Serialize(twice);
            });
        AssertThat(refused).StartsWith(
            $"The game will not load the changes to this level: the patches for '{GdbPath}' cannot be put together " +
            "(mods: Low, Mine). Alias 0x00000001 names two entries (0x200000");
        AssertThat(LevelGdbPatchCompiler.CheckLevelCombines(GdbPath, new[] { Overlay("Mine") }, () => throw new InvalidOperationException("Why")))
            .IsEqual($"The game will not load the changes to this level: the patches for '{GdbPath}' cannot be put together. Why.");
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AnAreaMadeLargerThanAHundredComesBackAtThatSize()
    {
        static bool Same(Transform3D a, Transform3D b) =>
            GdbTransformMath.AreTransformsEquivalent(a, b, 0.001f, 0.0001f * a.Basis.X.Length());

        Engine_Title before = Engine_Title.Active;
        try
        {
            foreach (Engine_Title title in new[] { Engine_Title.Fable2, Engine_Title.Fable3 })
            {
                Engine_Title.Active = title;
                foreach (string file in Directory.GetFiles(_directory))
                {
                    File.Delete(file);
                }

                // A trigger area as large as the games have them, turned as well.
                Node3D first = Open();
                Node3D area = Find(first, Table);
                area.Transform = new Transform3D(
                    area.Transform.Basis * new Basis(new Vector3(1f, 2f, 3f).Normalized(), 0.7f).Scaled(Vector3.One * 80f),
                    area.Transform.Origin);
                Save(first, "Below");
                Node3D second = Open("Below");
                AssertThat(Same(Find(second, Table).Transform, area.Transform)).IsTrue();

                // Made larger in a mod above: past 100, and far past it.
                Find(second, Table).Scale *= 1.3f;
                Find(second, Chair).Scale *= 456.25f;
                Find(second, Lamp).Scale *= 100f;
                Transform3D table = Find(second, Table).Transform;
                Transform3D chair = Find(second, Chair).Transform;
                Transform3D lamp = Find(second, Lamp).Transform;
                Save(second, "Mine", "Below");
                AssertThat(HeldScale(Table)!.Value).IsEqualApprox(104f, 0.01f);
                AssertThat(HeldScale(Chair)!.Value).IsEqualApprox(456.25f, 0.01f);

                Node3D third = Open("Below", "Mine");
                AssertThat(Find(third, Table).Basis.X.Length()).IsEqualApprox(104f, 0.01f);
                AssertThat(Find(third, Chair).Basis.X.Length()).IsEqualApprox(456.25f, 0.05f);
                AssertThat(Find(third, Lamp).Basis.X.Length()).IsEqualApprox(100f, 0.01f);
                AssertThat(Same(Find(third, Table).Transform, table)).IsTrue();
                AssertThat(Same(Find(third, Chair).Transform, chair)).IsTrue();
                AssertThat(Same(Find(third, Lamp).Transform, lamp)).IsTrue();
                AssertThat(Save(third, "Mine", "Below").NothingToSave).IsTrue();

                // Back to the size of the mod below, the mod above holds nothing of it any more.
                Find(third, Table).Scale /= 1.3f;
                AssertThat(Save(third, "Mine", "Below").RevertedCount).IsEqual(1);
                AssertThat(HeldScale(Table)).IsNull();
                AssertThat(Find(Open("Below", "Mine"), Table).Basis.X.Length()).IsEqualApprox(80f, 0.01f);
            }
        }
        finally
        {
            Engine_Title.Active = before;
        }

        // Only a size no level has is left out, and read as 1 like one that is no number.
        AssertThat(GdbTransformMath.IsUsableScale(100f)).IsTrue();
        AssertThat(GdbTransformMath.IsUsableScale(GdbTransformMath.MaxScale)).IsTrue();
        foreach (float damaged in new[] { GdbTransformMath.MaxScale * 2f, float.NaN, float.PositiveInfinity, 0f, -3f })
        {
            AssertThat(GdbTransformMath.IsUsableScale(damaged)).IsFalse();
            AssertThat(GdbTransformMath.BuildTransform(new GdbPlacement { Scale = damaged }).Basis.X.Length()).IsEqualApprox(1f, 0.0001f);
        }
    }

    private void Copy(Node3D level, uint record, float by)
    {
        Node3D original = Find(level, record);
        var copy = (Node3D)original.Duplicate();
        original.GetParent().AddChild(copy);
        copy.Position += new Vector3(by, 0f, 0f);
    }

    /// <summary>The size the mod's file states for a record, which the editor does not show when it is 0.</summary>
    private float? HeldScale(uint record) =>
        Held().Level?.Entries.Find(e => e.Id == record + 1)?.Properties
            .Find(p => p.NameHash == LevelGdbPatchCompiler.HashScale) is { } scale
            ? BitConverter.UInt32BitsToSingle(scale.Value)
            : null;

    private static byte[] BaseGdb() => Gdb(Table, Chair, Lamp, Unlisted);

    private static byte[] SharedGdb() => Gdb(Shared);

    private static byte[] Gdb(params uint[] records)
    {
        var db = new GdbPatchDatabase();
        db.Entries.Add(new GdbPatchEntry(Archetype, 0x01));
        float at = 1f;
        foreach (uint record in records)
        {
            GdbPatchEntry position = Entry(db, record + 2);
            GdbPatchEntry rotation = Entry(db, record + 3);
            foreach ((uint axis, float value) in new[] { (GdbView.HashVecX, at), (GdbView.HashVecY, 20f), (GdbView.HashVecZ, 5f) })
            {
                position.Properties.Add(new GdbPatchProperty(axis, GdbFieldType.Float, BitConverter.SingleToUInt32Bits(value)));
                rotation.Properties.Add(new GdbPatchProperty(axis, GdbFieldType.Float, BitConverter.SingleToUInt32Bits(0.1f)));
            }

            if (Engine_Title.Active == Engine_Title.Fable3)
            {
                rotation.Properties.Add(new GdbPatchProperty(GdbView.HashVecW, GdbFieldType.Float, BitConverter.SingleToUInt32Bits(0.985f)));
            }

            GdbPatchEntry component = Entry(db, record + 1);
            component.Properties.Add(new GdbPatchProperty(GdbView.HashParent, GdbFieldType.Reference, GdbHash.SimpleTransformComponent));
            component.Properties.Add(new GdbPatchProperty(GdbHash.Position, GdbFieldType.Reference, record + 2));
            component.Properties.Add(new GdbPatchProperty(GdbHash.Rotation, GdbFieldType.Reference, record + 3));
            GdbPatchEntry entity = Entry(db, record);
            entity.Properties.Add(new GdbPatchProperty(GdbView.HashParent, GdbFieldType.Reference, Archetype));
            entity.Properties.Add(new GdbPatchProperty(GdbHash.SimpleTransformComponent, GdbFieldType.Reference, record + 1));
            at += 10f;
        }

        return GdbWriter.Serialize(db);
    }

    private static GdbPatchEntry Entry(GdbPatchDatabase db, uint id)
    {
        var entry = new GdbPatchEntry(id, 0x01);
        db.Entries.Add(entry);
        return entry;
    }

    private (GdbView View, GdbSaveDocument Save) Data(params string[] mods)
    {
        (byte[] gdb, GdbSaveDocument save) = Files(mods);
        AssertThat(GdbView.TryParse(gdb, out GdbView view, out _)).IsTrue();
        return (view, save);
    }

    private (byte[] Gdb, GdbSaveDocument Save) Files(params string[] mods)
    {
        GdbSaveDocument save = Engine_GdbSaveMap.ParseDocument(Encoding.UTF8.GetBytes(_saveXml), out _);
        List<ModOverlay> overlays = mods.Where(m => m.Length != 0)
            .Select(Overlay).ToList();
        return GdbPatchCompositor.ComposeLevel(GdbPath, BaseGdb(), SavePath, save, overlays);
    }

    private ModOverlay Overlay(string mod) => new() { Name = mod, PackagePath = Package(mod), AssetRoot = Package(mod) };

    private static Transform3D PlaceOf(GdbView view, uint record)
    {
        AssertThat(Engine_GdbPlacements.TryLookupPlacement(view, record, string.Empty, true, out GdbPlacement placement)).IsTrue();
        return GdbTransformMath.BuildTransform(placement);
    }

    private Transform3D Original(uint record) => PlaceOf(Data().View, record);

    private Node3D Open(params string[] mods) => Open(mods, 0u);

    private Node3D Open(string mod, uint effectOnly) => Open(new[] { mod }, effectOnly);

    /// <summary>The level as the editor builds it with <paramref name="mods"/> enabled, lowest priority first.</summary>
    private Node3D Open(string[] mods, uint effectOnly)
    {
        (GdbView view, GdbSaveDocument save) = Data(mods);
        var root = new Node3D { Name = "Room" };
        _scenes.Add(root);
        root.SetMeta(LevelRecordMetadata.LevelGdbPathMeta, GdbPath);
        root.SetMeta(LevelRecordMetadata.LevelSavePathMeta, SavePath);
        bool grouped = _markers.Count != 0;
        var layers = new Dictionary<string, Node3D>();
        Node3D Layer(GdbSaveLayer layer, string group = "")
        {
            if (!layers.TryGetValue(group + "/" + layer.LayerName, out Node3D? container))
            {
                Node parent = root;
                if (grouped)
                {
                    foreach (string name in new[] { group, Engine_LevelProps.LayersContainerName })
                    {
                        Node? next = parent.GetNodeOrNull(name);
                        if (next is null)
                        {
                            next = new Node3D { Name = name };
                            parent.AddChild(next);
                        }

                        parent = next;
                    }
                }

                container = new Node3D { Name = layer.LayerName };
                LevelRecordMetadata.StampLayerContainer(container, layer.LayerName, layer.LayerTag, layer.LoadState);
                parent.AddChild(container);
                layers[group + "/" + layer.LayerName] = container;
            }

            return container;
        }

        foreach (GdbSaveLayer layer in grouped ? Enumerable.Empty<GdbSaveLayer>() : save.Layers)
        {
            Layer(layer);
        }

        for (int i = 0; i < view.RecordCount; i++)
        {
            uint record = view.RecordHash(i);
            if (record == Archetype ||
                !view.TryFindLocalRaw(i, GdbHash.SimpleTransformComponent, (int)GdbFieldType.Reference, out _, out _))
            {
                continue;
            }

            if (!save.TryGetEntity(record, out GdbSaveEntityEntry entity, out GdbSaveLayer? layer))
            {
                layer = new GdbSaveLayer("id_5A4CBED4", Engine_LevelProps.UnassignedLayerName, GdbSaveLoadState.AlwaysOn);
            }

            if (record != effectOnly)
            {
                view.TryFindLocalRaw(i, GdbView.HashParent, (int)GdbFieldType.Reference, out uint parent, out _);
                var node = new Node3D { Name = $"Prop [0x{record:X8}]", Transform = PlaceOf(view, record) };
                bool marker = _markers.Contains(record);
                LevelRecordMetadata.StampRecordNode(
                    node, record, parent, entity.EntityName ?? string.Empty, layer!.LayerName, layer.LayerTag, layer.LoadState,
                    "level", node.Transform, marker ? LevelNodeCategory.VillageOrNpcMarker : LevelNodeCategory.Prop);
                Layer(layer, !grouped ? string.Empty : marker ? "Markers" : "Props").AddChild(node);
            }

            // Every record has an effect as well, elsewhere and under a name of its own.
            var effect = new Node3D { Name = $"Fx_{record:X8}_{i}", Position = new Vector3(0f, 99f, 0f) };
            effect.SetMeta(LevelRecordMetadata.RecordHashMeta, (long)record);
            effect.SetMeta(Refii.Level.Engine_LevelFx.EffectHashMeta, 1L);
            root.AddChild(effect);
        }

        LevelRecordMetadata.WriteHashes(
            root, LevelRecordMetadata.EffectOnlyRecordHashesMeta, effectOnly == 0u ? Array.Empty<uint>() : new[] { effectOnly });
        LevelRecordMetadata.WriteHashes(
            root, LevelRecordMetadata.SpawnedRecordHashesMeta, LevelRecordMetadata.CollectPresentRecordHashes(root));
        return root;
    }

    private static Node3D Find(Node level, uint record)
    {
        foreach (Node child in level.GetChildren())
        {
            if (LevelRecordMetadata.GetRecordHash(child) == record && LevelRecordMetadata.SpeaksForRecord(child))
            {
                return (Node3D)child;
            }

            if (child.GetChildCount() != 0 && Find(child, record) is { } found)
            {
                return found;
            }
        }

        return null!;
    }

    private static void Move(Node3D level, uint record, float by) => Find(level, record).Position += new Vector3(by, 0f, 0f);

    private float Moved(Node3D level, uint record) => Find(level, record).Position.X - Original(record).Origin.X;

    private static void SetLayer(Node3D level, uint record, string layer, GdbSaveLoadState state)
    {
        Node3D node = Find(level, record);
        node.GetParent().RemoveChild(node);
        Node? container = level.GetNodeOrNull(layer);
        if (container is null)
        {
            var added = new Node3D { Name = layer };
            LevelRecordMetadata.StampLayerContainer(added, layer, "id_5A4CBED4", state);
            level.AddChild(added);
            container = added;
        }

        container.AddChild(node);
        node.SetMeta(LevelRecordMetadata.LayerNameMeta, layer);
        node.SetMeta(LevelRecordMetadata.LayerTagMeta, $"id_{Engine_GameHash.Fnv1(layer):X8}");
        node.SetMeta(LevelRecordMetadata.LayerLoadStateMeta, state.ToXmlAttribute());
    }

    private LevelPatchCompileResult Save(Node3D level, string mod = "Mine", params string[] below)
    {
        bool ok = TrySave(level, mod, out LevelPatchCompileResult result, out string error, below);
        AssertThat(error).IsEmpty();
        AssertThat(ok).IsTrue();
        return result;
    }

    private bool TrySave(
        Node3D level, string mod, out LevelPatchCompileResult result, out string error, params string[] below)
    {
        (GdbView view, GdbSaveDocument save) = Data(below);
        return LevelGdbPatchCompiler.SaveToModPackage(
            level, Package(mod), view, save, GdbMulti.Build(new[] { SharedGdb() }), out result, out error);
    }

    private LevelModPatches Held()
    {
        AssertThat(LevelGdbPatchCompiler.TryReadExistingPatches(Package(), GdbPath, SavePath, out LevelModPatches held, out _)).IsTrue();
        return held;
    }
}
