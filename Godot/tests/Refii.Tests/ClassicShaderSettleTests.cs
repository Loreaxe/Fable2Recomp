namespace Refii.Tests;

using System;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using Refii.Models;

/// <summary>
/// A level's ground waits for each layer's shader (Engine_ClassicShaders.Settle), and on a worker each
/// wait is a turn of the main thread. A shader that is made is waited for once, however many layers use
/// it; one that is not made yet is always waited for, so no layer keeps the version without the light map.
/// </summary>
[TestSuite]
public class ClassicShaderSettleTests
{
    private static Shader Tracked()
    {
        var shader = new Shader { Code = "shader_type spatial;\nvoid fragment() { ALBEDO = vec3(1.0); }\n" };
        Engine_ClassicShaders.TrackForTest(shader);
        return shader;
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AMadeShaderTakesOneTurnForAllItsLayers()
    {
        using Shader shader = Tracked();
        int turns = 0;
        for (int layer = 0; layer < 100; layer++)
        {
            Engine_ClassicShaders.Settle(shader, work => { turns++; work(); });
        }
        AssertThat(turns).IsEqual(1);
        AssertThat(Engine_ClassicShaders.Settled(shader)).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AShaderStillCompilingIsWaitedFor()
    {
        using Shader shader = Tracked();
        AssertThat(Engine_ClassicShaders.Settled(shader)).IsFalse();
        bool made = false;
        Engine_ClassicShaders.Settle(shader, work => { work(); made = true; });
        AssertThat(made).IsTrue();
        AssertThat(Engine_ClassicShaders.Settled(shader)).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AnUploadThatNeverRanIsAskedForAgain()
    {
        // The exit and a lost device release the waiting workers without running their work.
        using Shader shader = Tracked();
        Engine_ClassicShaders.Settle(shader, _ => { });
        int turns = 0;
        Engine_ClassicShaders.Settle(shader, work => { turns++; work(); });
        AssertThat(turns).IsEqual(1);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AShaderOfAnotherOriginStillGoesThroughTheUpload()
    {
        using var shader = new Shader { Code = "shader_type spatial;\n" };
        int turns = 0;
        Engine_ClassicShaders.Settle(shader, work => { turns++; work(); });
        AssertThat(turns).IsEqual(1);
    }
}
