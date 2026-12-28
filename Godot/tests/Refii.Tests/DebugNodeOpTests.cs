using System.Collections.Generic;
using System.Text.Json;
using GdUnit4;
using Godot;
using Refii.Core;
using Refii.Game;
using Refii.Level;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>The debug channel's `node` op: which nodes it answers with, in what order, and that its reply can be written.</summary>
[TestSuite]
public sealed class DebugNodeOpTests
{
    private static Dictionary<string, object?> Ask(string request, Node root)
    {
        using JsonDocument document = JsonDocument.Parse(request);
        Dictionary<string, object?> reply = GameDebugServer.DescribeNodes(document.RootElement, root, root.GetViewport());
        AssertThat(Engine_Json.SerializeGraph(reply, typeof(Dictionary<string, object?>)).Length).IsGreater(2);
        return reply;
    }

    private static Dictionary<string, object?> Node(Dictionary<string, object?> reply, int i) =>
        (Dictionary<string, object?>)((List<object?>)reply["nodes"]!)[i]!;

    [TestCase]
    [RequireGodotRuntime]
    public void NodesAreFoundByNameModelAndPlace()
    {
        var root = new Node3D { Name = "NodeOp" };
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(root);
        try
        {
            using var box = new BoxMesh { Size = new Vector3(2f, 2f, 2f) };
            box.Material = new ShaderMaterial { Shader = new Shader { Code = "shader_type spatial;\nrender_mode cull_disabled, unshaded;\nvoid fragment() { ALBEDO = vec3(1.0); }" } };
            var far = new MeshInstance3D { Name = "FlagFar", Mesh = box, Position = new Vector3(10f, 0f, 0f) };
            var close = new MeshInstance3D { Name = "Other", Mesh = box, Position = new Vector3(4f, 0f, 0f), Visible = false };
            close.SetMeta(Engine_PropStreamer.ModelPathMeta, "Art/Props/Flag.mdl");
            var copies = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = box, InstanceCount = 2 };
            copies.SetInstanceTransform(0, new Transform3D(Basis.Identity, new Vector3(30f, 0f, 0f)));
            copies.SetInstanceTransform(1, new Transform3D(Basis.Identity, new Vector3(20f, 0f, 0f)));
            var batch = new MultiMeshInstance3D { Name = "Trees", Multimesh = copies };
            root.AddChild(far);
            root.AddChild(close);
            root.AddChild(batch);
            Engine_PropFade.StateBand(far, Vector4.Zero, new Vector4(20f, 0.05f, 1f, 0f), Vector3.Zero);

            Dictionary<string, object?> reply = Ask("{\"name\":\"flag\",\"near\":[0,0,0],\"count\":9}", root);
            AssertThat((int)reply["matched"]!).IsEqual(2);
            AssertThat(Node(reply, 0)["model"] as string).IsEqual("Art/Props/Flag.mdl");
            AssertThat((double)Node(reply, 0)["distance"]!).IsEqual(3.0);
            AssertThat(Node(reply, 0)["notDrawn"] as string).IsEqual("hidden");
            AssertThat((string)Node(reply, 1)["path"]!).EndsWith("FlagFar");
            AssertThat(Node(reply, 1).ContainsKey("fade")).IsTrue();
            var surface = (Dictionary<string, object?>)((List<object?>)Node(reply, 1)["surfaces"]!)[0]!;
            AssertThat((string)surface["mesh"]!).Contains("cull_disabled, unshaded");
            AssertThat(surface["override"]).IsNull();

            AssertThat((int)Ask("{\"name\":\"flag\",\"near\":[0,0,0],\"radius\":5,\"brief\":true}", root)["matched"]!).IsEqual(1);
            // The game's own axes: x turned, y and z changed over.
            AssertThat((double)Node(Ask("{\"name\":\"flagfar\",\"near\":[-10,0,3],\"guest\":true}", root), 0)["distance"]!).IsEqual(2.0);

            // Looking down the x axis from the origin: the hidden box is passed over, the far one is mid picture.
            var camera = new Camera3D { Name = "Eye" };
            root.AddChild(camera);
            camera.LookAt(new Vector3(10f, 0f, 0f));
            camera.MakeCurrent();
            Dictionary<string, object?> seen = Ask("{\"name\":\"flag\",\"drawn\":true,\"screen\":[0.4,0.4,0.6,0.6]}", root);
            AssertThat(((List<object?>)seen["nodes"]!).Count).IsEqual(1);
            AssertThat(Node(seen, 0)["notDrawn"]).IsNull();
            AssertThat(Node(seen, 0)["screen"]).IsNotNull();
            var fade = (Dictionary<string, object?>)Node(seen, 0)["fade"]!;
            AssertThat((double)fade["kept"]!).IsEqual(0.5);
            AssertThat(((List<object?>)Ask("{\"name\":\"flag\",\"drawn\":true,\"screen\":[0,0,1,0.05]}", root)["nodes"]!).Count).IsEqual(0);
            Ask("{\"name\":\"trees\",\"near\":[0,0,0],\"screen\":[0,0,1,0.2]}", root);
        }
        finally
        {
            root.Free();
        }
    }

    [TestCase]
    public void TheNearestCopyIsReadFromABatchsRows()
    {
        // Two copies of sixteen floats, a colour behind each transform.
        var buffer = new float[32];
        (buffer[3], buffer[7], buffer[11]) = (30f, 1f, 2f);
        (buffer[19], buffer[23], buffer[27]) = (20f, 3f, 4f);
        (int index, Vector3 at) = GameDebugServer.NearestOrigin(buffer, 16, new Transform3D(Basis.Identity, new Vector3(1f, 0f, 0f)), Vector3.Zero);
        AssertThat(index).IsEqual(1);
        AssertThat(at).IsEqual(new Vector3(21f, 3f, 4f));
    }

    [TestCase]
    public void ABandKeepsWhatTheShaderKeeps()
    {
        Vector4 fadeIn = new(10f, 0.1f, 1f, 0f), fadeOut = new(100f, 0.05f, 2f, 0f);
        AssertThat(Engine_PropFade.BandFactor(fadeIn, fadeOut, 5f)).IsEqual(0f);
        AssertThat(Engine_PropFade.BandFactor(fadeIn, fadeOut, 15f)).IsEqual(0.5f);
        AssertThat(Engine_PropFade.BandFactor(fadeIn, fadeOut, 50f)).IsEqual(1f);
        AssertThat(Engine_PropFade.BandFactor(fadeIn, fadeOut, 90f)).IsEqual(0.25f);
        AssertThat(Engine_PropFade.BandFactor(Vector4.Zero, Vector4.Zero, 500f)).IsEqual(1f);
    }
}
