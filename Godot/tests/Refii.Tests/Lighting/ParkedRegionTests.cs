namespace Refii.Tests.Lighting;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using Refii.Core;
using Refii.Fx;
using Refii.Level;
using Refii.Lighting;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>
/// A region taken out of the tree and put back (Fable 3's Sanctuary and the world behind it) comes
/// back with its lights, its effects and its culling; one that is freed takes its lights with it.
/// </summary>
[TestSuite]
public class ParkedRegionTests
{
    private static SceneTree Tree => (SceneTree)Engine.GetMainLoop();

    private static (Node3D Region, OmniLight3D Lamp) Region(string name, Vector3 lampAt)
    {
        var region = new Node3D { Name = name };
        var lamp = new OmniLight3D { Name = "Lamp", Position = lampAt, OmniRange = 8f, LightEnergy = 2f };
        region.AddChild(lamp);
        Engine_LevelLights.RegisterPlacedLight(lamp);
        return (region, lamp);
    }

    private static float LitAt(Vector3 at)
    {
        var lit = new float[3];
        Engine_LevelLights.AddLightsAt(at, lit);
        return lit[0];
    }

    private static List<Light3D> Registered()
    {
        var lights = new List<Light3D>();
        Engine_LevelLights.SnapshotLights(lights);
        return lights;
    }

    /// <summary>Past the four frames a set of samples is kept for.</summary>
    private static async Task PastTheSampleCache()
    {
        for (int i = 0; i < 6; i++)
        {
            await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    /// <summary>The light budget passes once a frame.</summary>
    private static async Task NextFrame() => await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);

    private static StaticShadowMapContainer Atlas(int slices)
    {
        var images = new Godot.Collections.Array<Image>();
        for (int i = 0; i < slices; i++)
        {
            images.Add(Image.CreateEmpty(4, 4, false, Image.Format.Rh));
        }

        var texture = new Texture2DArray();
        texture.CreateFromImages(images);
        return new StaticShadowMapContainer
        {
            AtlasSize = 2048,
            SliceCount = slices,
            LightRects = new Dictionary<ulong, Vector4>(),
            Texels = Array.Empty<ushort>(),
            RuntimeTextureArray = texture,
        };
    }

    /// <summary>
    /// The shaders hold a light's slice to the last slice stated: Brightwall's twelve read through
    /// the Sanctuary's five gave half the town's lights another light's shadows.
    /// </summary>
    [TestCase]
    [RequireGodotRuntime]
    public void AParkedTownComesBackWithEverySliceOfItsShadowAtlas()
    {
        try
        {
            Engine_LevelShadowMaps.RestoreParked(Atlas(12), "town");
            AssertThat(Engine_LevelShadowMaps.BoundAtlasShape).IsEqual(new Vector4(2048f, 2048f, 1f / 2048f, 11f));

            (StaticShadowMapContainer? town, string key) = Engine_LevelShadowMaps.DetachCurrentForPark();
            AssertThat(Engine_LevelShadowMaps.BoundAtlasShape).IsEqual(new Vector4(4f, 4f, 0.25f, 0f));
            Engine_LevelShadowMaps.RestoreParked(Atlas(5), "sanctuary");
            AssertThat(Engine_LevelShadowMaps.BoundAtlasShape.W).IsEqual(4f);

            Engine_LevelShadowMaps.DetachCurrentForPark();
            Engine_LevelShadowMaps.RestoreParked(town, key);
            AssertThat(Engine_LevelShadowMaps.BoundAtlasShape.W).IsEqual(11f);
        }
        finally
        {
            Engine_LevelShadowMaps.DetachCurrentForPark();
        }
    }

    /// <summary>A sun changed by code that does not say so is told apart from the known writers.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public void TheSunSaysWhoLastChangedIt()
    {
        var sun = new DirectionalLight3D();
        try
        {
            Engine_SunTrace.Begin(sun);
            sun.LightEnergy = 0.25f;
            Engine_SunTrace.Note(sun, "sun update");
            sun.Visible = false;
            string said = Engine_SunTrace.Describe(sun);
            AssertThat(said).Contains("energy=sun update@");
            AssertThat(said).Contains($"visible={Engine_SunTrace.Unknown}@");
            AssertThat(said).Contains("shadow=built@");
        }
        finally
        {
            sun.Free();
        }
    }

    /// <summary>The effect that asks stands in the snow; the lamps it cost were the Sanctuary's.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public async Task AnEffectAskingForLightLeavesAParkedRegionItsLamps()
    {
        Engine_LevelLights.ClearHostRecords();
        (Node3D hub, OmniLight3D hubLamp) = Region("Hub", new Vector3(0f, 2f, 0f));
        Tree.Root.AddChild(hub);
        Node3D? world = null;
        try
        {
            AssertThat(LitAt(Vector3.Zero)).IsGreater(0f);

            Tree.Root.RemoveChild(hub);
            (world, OmniLight3D worldLamp) = Region("World", new Vector3(500f, 2f, 0f));
            Tree.Root.AddChild(world);

            AssertThat(LitAt(new Vector3(500f, 0f, 0f))).IsGreater(0f);
            // Parked, it lights nothing where it stood, but it is still there to come back.
            AssertThat(LitAt(Vector3.Zero)).IsEqual(0f);
            AssertThat(Registered().Contains(hubLamp)).IsTrue();
            AssertThat(Registered().Contains(worldLamp)).IsTrue();

            Tree.Root.RemoveChild(world);
            Tree.Root.AddChild(hub);
            await PastTheSampleCache();
            AssertThat(LitAt(Vector3.Zero)).IsGreater(0f);
            AssertThat(LitAt(new Vector3(500f, 0f, 0f))).IsEqual(0f);
        }
        finally
        {
            Engine_LevelLights.ClearHostRecords();
            hub.Free();
            world?.Free();
        }
    }

    /// <summary>Either game: a region's lamps are registered while it is built, before it is mounted.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public async Task ARegionStillBeingBuiltKeepsItsLamps()
    {
        Engine_LevelLights.ClearHostRecords();
        (Node3D next, _) = Region("Next", new Vector3(0f, 2f, 0f));
        try
        {
            AssertThat(LitAt(Vector3.Zero)).IsEqual(0f);
            Tree.Root.AddChild(next);
            await PastTheSampleCache();
            AssertThat(LitAt(Vector3.Zero)).IsGreater(0f);
        }
        finally
        {
            Engine_LevelLights.ClearHostRecords();
            next.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task AFreedRegionTakesItsLampsWithIt()
    {
        Engine_LevelLights.ClearHostRecords();
        (Node3D told, OmniLight3D toldLamp) = Region("Told", Vector3.Zero);
        (Node3D untold, _) = Region("Untold", Vector3.Zero);
        (Node3D standing, OmniLight3D standingLamp) = Region("Standing", new Vector3(500f, 2f, 0f));
        Tree.Root.AddChild(standing);
        try
        {
            // The way a parked region goes: a reader that caches the set by generation sees it move
            // before the nodes die, so it never holds a dead one.
            int generation = Engine_LevelLights.LightRegistryGeneration;
            AssertThat(Engine_LevelLights.ForgetLightsUnder(told)).IsEqual(1);
            AssertThat(Engine_LevelLights.LightRegistryGeneration).IsGreater(generation);
            AssertThat(Registered().Contains(toldLamp)).IsFalse();
            AssertThat(Registered().Count).IsEqual(2);
            generation = Engine_LevelLights.LightRegistryGeneration;
            AssertThat(Engine_LevelLights.ForgetLightsUnder(told)).IsEqual(0);
            AssertThat(Engine_LevelLights.LightRegistryGeneration).IsEqual(generation);
            told.Free();

            // And one freed without a word is dropped by the next that asks.
            untold.Free();
            await PastTheSampleCache();
            AssertThat(LitAt(new Vector3(500f, 0f, 0f))).IsGreater(0f);
            AssertThat(Engine_LevelLights.LightRegistryGeneration).IsGreater(generation);
            List<Light3D> left = Registered();
            AssertThat(left.Count).IsEqual(1);
            AssertThat(ReferenceEquals(left[0], standingLamp)).IsTrue();
        }
        finally
        {
            Engine_LevelLights.ClearHostRecords();
            standing.Free();
        }
    }

    /// <summary>The light budget over a park: the run's own steps, a walk included.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public async Task TheLightBudgetShowsAParkedRegionsLampsAgain()
    {
        Engine_LevelLights.ClearHostRecords();
        Engine_LightShadowBudget.ClearRegionCaches();
        Engine_VisibilityOracle.Clear();
        (Node3D hub, OmniLight3D hubLamp) = Region("Hub", new Vector3(0f, 0f, -5f));
        var hubBudget = new Engine_LightShadowBudget();
        hub.AddChild(hubBudget);
        var camera = new Camera3D { Current = true };
        Tree.Root.AddChild(camera);
        Tree.Root.AddChild(hub);
        Node3D? world = null;
        try
        {
            await NextFrame();
            hubBudget._Process(1.0);
            int slots = Engine_VisibilityOracle.ActiveCount;
            AssertThat(slots).IsGreater(0);

            // Parked as GameWorld parks it; the world comes up and an effect asks for light.
            Tree.Root.RemoveChild(hub);
            Engine_VisibilityOracle.Clear();
            (world, _) = Region("World", new Vector3(0f, 0f, -5f));
            var worldBudget = new Engine_LightShadowBudget();
            world.AddChild(worldBudget);
            Tree.Root.AddChild(world);
            LitAt(Vector3.Zero);
            await NextFrame();
            worldBudget._Process(1.0);
            // Another region's baked light may hide it meanwhile; the budget decides anew.
            hubLamp.Visible = false;
            // The parked lamp takes no slot from the one that stands.
            AssertThat(Engine_VisibilityOracle.ActiveCount).IsEqual(slots);

            Tree.Root.RemoveChild(world);
            Engine_VisibilityOracle.Clear();
            Tree.Root.AddChild(hub);
            await NextFrame();
            hubBudget._Process(1.0);
            AssertThat(hubLamp.Visible).IsTrue();
            AssertThat(Engine_VisibilityOracle.ActiveCount).IsEqual(slots);
        }
        finally
        {
            Engine_LevelLights.ClearHostRecords();
            Engine_LightShadowBudget.ClearRegionCaches();
            hub.Free();
            world?.Free();
            camera.Free();
            Engine_VisibilityOracle.Clear();
        }
    }

    private static StaticLightingContainer Bake(ulong lightKey) => new()
    {
        Quality = BakeQualityTier.Low,
        CellsX = 1,
        CellsY = 1,
        CellsZ = 1,
        BrickCount = 1,
        PoolSideBricks = 1,
        BoundsMin = Vector3.Zero,
        BoundsSize = Vector3.One,
        IndirectionRgba8 = Array.Empty<byte>(),
        IndoorRgb9E5 = Array.Empty<uint>(),
        NightRgb9E5 = Array.Empty<uint>(),
        SkyRgb9E5 = Array.Empty<uint>(),
        DirRgba8 = Array.Empty<byte>(),
        LightKeys = new[] { lightKey },
        LightGridCellsX = 1,
    };

    /// <summary>
    /// A steady light has the same energy before and after the visit, and the baked table was emptied in
    /// between: it is written again all the same. Seen in the Brightwall pub, whose blue lights went out.
    /// </summary>
    [TestCase]
    [RequireGodotRuntime]
    public void ASteadyBakedLightShinesAgainWhenItsRegionComesBack()
    {
        const ulong townKey = 0x7A01UL;
        const ulong hubKey = 0x7A02UL;
        StaticLightingContainer town = Bake(townKey);
        Engine_LightShadowBudget.ClearRegionCaches();
        (Node3D region, OmniLight3D lamp) = Region("Town", new Vector3(0f, 0f, -5f));
        AssertThat(Engine_LightTable.Register(lamp, townKey, fixedPlacement: true)).IsTrue();
        var lights = new Light3D[] { lamp };
        Tree.Root.AddChild(region);
        try
        {
            Engine_BakedLightTable.BindBakedContainer(town);
            Engine_LightShadowBudget.SyncAndStepForTest(lights);
            AssertThat(Engine_BakedLightTable.TryGetSlot(townKey, out int slot)).IsTrue();
            float before = Engine_BakedLightTable.RadianceOf(slot);
            AssertThat(before).IsGreater(0f);

            // The other region stands with its own bake and the budget goes on running.
            Tree.Root.RemoveChild(region);
            Engine_BakedLightTable.BindBakedContainer(Bake(hubKey));
            Engine_LightShadowBudget.SyncAndStepForTest(lights);
            Tree.Root.AddChild(region);
            Engine_BakedLightTable.BindBakedContainer(town);
            Engine_LightShadowBudget.SyncAndStepForTest(lights);
            AssertThat(Engine_BakedLightTable.RadianceOf(slot)).IsEqual(before);

            // The same bake bound twice with no step in between empties the table just the same.
            Engine_BakedLightTable.BindBakedContainer(null);
            Engine_BakedLightTable.BindBakedContainer(town);
            Engine_LightShadowBudget.SyncAndStepForTest(lights);
            AssertThat(Engine_BakedLightTable.RadianceOf(slot)).IsEqual(before);
        }
        finally
        {
            Engine_BakedLightTable.BindBakedContainer(null);
            Engine_LightShadowBudget.ClearRegionCaches();
            region.Free();
            Engine_VisibilityOracle.Clear();
        }
    }

    private const string Effect = "parked_flame";

    private static FxBank Bank()
    {
        var emitter = new FxEmitter { TypeId = 0, SubType = 1, MaxActive = 8, InitialNum = 4, SpawnRadius = 0.2f, AttachToRoot = true };
        emitter.Fades = new[] { 0.5f, 1f, 30f, 40f };
        for (int i = 0; i < 28; i++)
        {
            emitter.Generic[i] = Engine_FxBank.MakeTimeline(i, i == 2 ? new[] { (0f, 6f) } : Array.Empty<(float, float)>());
        }
        emitter.Vec0 = Engine_FxBank.MakeVecTimeline(0, Array.Empty<(float, float, float, float)>());
        emitter.Vec1 = Engine_FxBank.MakeVecTimeline(1, new[] { (0f, 1f, 1f, 1f) });
        emitter.Vec2 = Engine_FxBank.MakeVecTimeline(2, Array.Empty<(float, float, float, float)>());
        emitter.LightColour = Engine_FxBank.MakeVecTimeline(3, Array.Empty<(float, float, float, float)>());
        Engine_FxBank.LinkParameters(emitter);

        var bank = new FxBank { Ok = true };
        bank.Emitters.Add(emitter);
        var sprites = new FxSystemDef { Mode = 1, LoopCount = -1, LastStartFrames = 30, ChildCount = 1 };
        sprites.Visuals.Add(new FxVisual { HasTexture = true, Texture = "art/fx/pfx_textures/flame.tex", HasColor = true, Color = new[] { 1f, 1f, 1f }, ColorSq = new[] { 1f, 1f, 1f }, HasSize = true, SizeX = 0.4f, SizeY = 0.4f, HasAlpha = true, Alpha = 1f });
        bank.Systems.Add(sprites);
        var effect = new FxEffect { NameHash = FxBank.Fnv1Lower(Effect), Name = Effect, UpdateFrequency = 1 };
        effect.Parts.Add(new FxEffectPart(0, 0, 1, 0));
        bank.Effects.Add(effect);
        return bank;
    }

    private static int Instances(FableFx fx)
    {
        object system = typeof(FableFx).GetField("_system", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fx)!;
        return ((Engine_FxSystem)system).IsEmpty ? 0 : 1;
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AParkedRegionsEffectPlaysAgain()
    {
        Engine_VisibilityOracle.Clear();
        var camera = new Camera3D { Current = true };
        var region = new Node3D { Name = "Region" };
        var fx = new FableFx { EffectName = Effect, BankOverride = Bank(), Position = new Vector3(0f, 0f, -5f) };
        region.AddChild(fx);
        Tree.Root.AddChild(camera);
        Tree.Root.AddChild(region);
        try
        {
            FableFx.BeginBuildBudgetFrame();
            fx.Step(1.0 / 30.0, camera);
            AssertThat(Instances(fx)).IsEqual(1);
            AssertThat(Engine_VisibilityOracle.ActiveCount).IsEqual(1);

            Tree.Root.RemoveChild(region);
            Engine_VisibilityOracle.Clear();
            Tree.Root.AddChild(region);
            FableFx.BeginBuildBudgetFrame();
            fx.Step(1.0 / 30.0, camera);
            AssertThat(Instances(fx)).IsEqual(1);
            AssertThat(Engine_VisibilityOracle.ActiveCount).IsEqual(1);

            // An effect of no region stands through the change and is culled on its own box after it.
            Engine_VisibilityOracle.Clear();
            long stale = Engine_VisibilityOracle.StaleHandleUses;
            FableFx.BeginBuildBudgetFrame();
            fx.Step(1.0 / 30.0, camera);
            AssertThat(Engine_VisibilityOracle.ActiveCount).IsEqual(1);
            AssertThat(Engine_VisibilityOracle.StaleHandleUses).IsEqual(stale);
        }
        finally
        {
            region.Free();
            camera.Free();
            Engine_VisibilityOracle.Clear();
        }
    }

    [TestCase]
    public void AHolderLetsGoOfAHandleFromBeforeClear()
    {
        Engine_VisibilityOracle.Clear();
        try
        {
            int none = -1;
            AssertThat(Engine_VisibilityOracle.Holds(ref none)).IsFalse();
            int handle = Engine_VisibilityOracle.Register(
                Engine_VisibilityOracle.VisibilityCategory.Fx, Vector3.Zero, Vector3.One);
            int before = handle;
            AssertThat(Engine_VisibilityOracle.Holds(ref handle)).IsTrue();
            AssertThat(handle).IsEqual(before);

            Engine_VisibilityOracle.Clear();
            long stale = Engine_VisibilityOracle.StaleHandleUses;
            AssertThat(Engine_VisibilityOracle.Holds(ref handle)).IsFalse();
            AssertThat(handle).IsEqual(-1);
            AssertThat(Engine_VisibilityOracle.StaleHandleUses).IsEqual(stale);
        }
        finally
        {
            Engine_VisibilityOracle.Clear();
        }
    }

    /// <summary>The mist and the decals hang from the session, not the region, so they stand through the change.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public void MistAndDecalsAreCulledAgainAfterARegionChange()
    {
        Engine_VisibilityOracle.Clear();
        var host = new Node3D { Name = "Session" };
        Tree.Root.AddChild(host);
        var volumes = new[]
        {
            new Engine_ClassicMist.Volume
            {
                Min = Vector3.Zero, Max = new Vector3(10f, 10f, 4f), Extents = new Vector3(10f, 10f, 4f), Density = 0.1f, Weight = 1f,
            },
        };
        try
        {
            Engine_ModernMist mist = Engine_ModernMist.Ensure(host);
            Engine_ModernMist.SetLevelVolumesRaw(volumes);
            mist.Pump();
            AssertThat(Engine_VisibilityOracle.ActiveCount).IsEqual(1);

            Engine_ModernDecals decals = Engine_ModernDecals.Ensure(host);
            var ring = (Array)typeof(Engine_ModernDecals)
                .GetField("_drawn", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(decals)!;
            object slot = ring.GetValue(0)!;
            var decal = new Decal { TopLevel = true };
            decals.AddChild(decal);
            slot.GetType().GetField("Node")!.SetValue(slot, decal);
            slot.GetType().GetField("HalfExtents")!.SetValue(slot, Vector3.One);
            ring.SetValue(slot, 0);
            MethodInfo cull = typeof(Engine_ModernDecals)
                .GetMethod("ApplyOracleVisibility", BindingFlags.NonPublic | BindingFlags.Instance)!;
            cull.Invoke(decals, new object[] { 50f });
            AssertThat(Engine_VisibilityOracle.ActiveCount).IsEqual(2);

            // Away and back to a region with the same mist, as a restored one has.
            long stale = Engine_VisibilityOracle.StaleHandleUses;
            for (int change = 0; change < 2; change++)
            {
                Engine_VisibilityOracle.Clear();
                Engine_ModernMist.SetLevelVolumesRaw(null);
                Engine_ModernMist.SetLevelVolumesRaw(volumes);
                for (int frame = 0; frame < 3; frame++)
                {
                    mist.Pump();
                    cull.Invoke(decals, new object[] { 50f });
                }
                AssertThat(Engine_VisibilityOracle.ActiveCount).IsEqual(2);
            }

            // And a clearing with the same region standing.
            Engine_VisibilityOracle.Clear();
            mist.Pump();
            cull.Invoke(decals, new object[] { 50f });
            AssertThat(Engine_VisibilityOracle.ActiveCount).IsEqual(2);
            AssertThat(Engine_VisibilityOracle.StaleHandleUses).IsEqual(stale);
        }
        finally
        {
            Engine_ModernMist.SetLevelVolumesRaw(null);
            host.Free();
            Engine_VisibilityOracle.Clear();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public async Task AParkedRegionsHeatHazeIsKeptUntilItIsFreed()
    {
        const uint Record = 0x0BADF00Du;
        var meshes = (IList)typeof(Engine_DisplacementMeshes)
            .GetField("Meshes", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        int before = meshes.Count;
        var region = new Node3D { Name = "Region" };
        var haze = new MeshInstance3D { Mesh = new BoxMesh() };
        region.AddChild(haze);
        Tree.Root.AddChild(region);
        Engine_DisplacementMeshes.NoteRecord(Record);
        try
        {
            AssertThat(Engine_DisplacementMeshes.Adopt(Record, haze, haze.Mesh)).IsTrue();
            Engine_DisplacementMeshes.Pump();
            AssertThat(meshes.Count).IsEqual(before + 1);
            Tree.Root.RemoveChild(region);
            Engine_DisplacementMeshes.Pump();
            AssertThat(meshes.Count).IsEqual(before + 1);
            Tree.Root.AddChild(region);
            Engine_DisplacementMeshes.Pump();
            AssertThat(meshes.Count).IsEqual(before + 1);
        }
        finally
        {
            region.Free();
            Engine_DisplacementMeshes.Pump();
            await PastTheSampleCache();
        }
        AssertThat(meshes.Count).IsEqual(before);
    }
}
