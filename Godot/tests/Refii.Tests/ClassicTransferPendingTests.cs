using System;
using System.Collections;
using System.Reflection;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using Refii.Bnk;
using Refii.Core;
using Refii.Lighting;
using Refii.Models;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// A placement whose transfer pair is still compiling takes it once the compile is done, although
/// its light has not changed since. Needs the installed game's files; passes unasked without them.
/// </summary>
[TestSuite]
public sealed class ClassicTransferPendingTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
    private const string Model = "Art/Environment/Regions/Bowerstone/Props/dotXSI/BS_BuntingLong/BS_BuntingLong.mdl";

    [TestCase]
    [RequireGodotRuntime]
    public async Task APairThatWaitedForItsShaderIsAppliedAfterwards()
    {
        string? data = System.Environment.GetEnvironmentVariable("REFII_GAME_DATA");
        if (string.IsNullOrEmpty(data) || !System.IO.Directory.Exists(data))
        {
            GD.Print("[test] no installed game: the waiting transfer pair is not checked");
            return;
        }
        using BnkFileSystem files = BnkFileSystem.Mount(data);
        byte[]? Read(string path) => files.TryGetFile(path.Replace('\\', '/'), out var file) ? file.ReadAllBytes() : null;
        if (Read(Model) is not { } bytes)
        {
            GD.Print("[test] the model is not in the installed game: the waiting transfer pair is not checked");
            return;
        }

        var before = Engine_BnkMeshLoader.Resolver;
        FieldInfo latched = typeof(Engine_RendererMode).GetField("_latched", Hidden)!;
        var done = new TaskCompletionSource<Exception?>();
        Engine_BnkMeshLoader.SetResolver(Read);
        Engine_RendererMode.ForceLatchForTest(false, true);
        latched.SetValue(null, true);
        try
        {
            Callable.From(() =>
            {
                try
                {
                    Check(bytes);
                    done.SetResult(null);
                }
                catch (Exception e)
                {
                    done.SetResult(e);
                }
            }).CallDeferred();
            if (await done.Task is { } failed)
            {
                throw new InvalidOperationException(failed.Message, failed);
            }
        }
        finally
        {
            Engine_RendererMode.ResetForTest();
            Engine_BnkMeshLoader.SetResolver(before);
        }
    }

    private static void Check(byte[] bytes)
    {
        if (!Engine_ClassicShaders.Available)
        {
            GD.Print("[test] no translated shaders: the waiting transfer pair is not checked");
            return;
        }
        ArrayMesh mesh = Engine_MdlMesh.TryCreateMesh(bytes, Model, out _, out _)!;
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        MeshInstance3D Placement()
        {
            var node = new MeshInstance3D { Mesh = mesh };
            root.AddChild(node);
            node.SetMeta(Engine_LevelBakedLighting.ProbeMetaName, new Godot.Collections.Array<Vector4>
            {
                new(0.4f, 0f, 0f, 0f), new(0.3f, 0f, 0f, 0f), new(0.2f, 0f, 0f, 0f),
            });
            Engine_ClassicTransfer.Apply(node);
            return node;
        }

        MeshInstance3D first = Placement();
        MeshInstance3D? second = null;
        try
        {
            AssertThat(Engine_ClassicTransfer.SurfaceOverride(first, 0)).IsNotNull();

            // The same shaders again, compiling as they are in a region's first frames.
            Engine_ClassicMaterial.ClearRegionCaches();
            SetReady(false);
            second = Placement();
            AssertThat(Engine_ClassicTransfer.SurfaceOverride(second, 0)).IsNull();
            AssertThat(Engine_ClassicTransfer.PendingCount).IsGreater(0);

            SetReady(true);
            Engine_ClassicTransfer.PumpPending();
            AssertThat(Engine_ClassicTransfer.SurfaceOverride(second, 0)).IsNotNull();
            AssertThat(ReferenceEquals(second.GetSurfaceOverrideMaterial(0),
                Engine_ClassicTransfer.SurfaceOverride(second, 0))).IsTrue();
            AssertThat(Engine_ClassicTransfer.PendingCount).IsEqual(0);

            // The debug channel's `node` op tells the pair and the row apart from the plain material.
            using var request = System.Text.Json.JsonDocument.Parse("{\"near\":[0,0,0],\"count\":200}");
            string said = Engine_Json.SerializeGraph(Refii.Game.GameDebugServer.DescribeNodes(request.RootElement, second, null),
                typeof(System.Collections.Generic.Dictionary<string, object?>));
            GD.Print("[test] " + said);
            AssertThat(said).Contains("AMB2").Contains("ps=").Contains("\"waiting\":false");
        }
        finally
        {
            SetReady(true);
            first.Free();
            second?.Free();
        }
    }

    private static void SetReady(bool ready)
    {
        var composed = (IEnumerable)typeof(Engine_ClassicShaders).GetField("Composed", Hidden)!.GetValue(null)!;
        foreach (object pair in composed)
        {
            object at = pair.GetType().GetProperty("Value")!.GetValue(pair)!;
            at.GetType().GetField("Ready")!.SetValue(at, ready);
        }
    }
}
