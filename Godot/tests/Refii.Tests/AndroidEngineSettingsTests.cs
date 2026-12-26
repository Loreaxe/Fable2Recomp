using GdUnit4;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// The settings our own engine put the former Android template patches behind, which default to off
/// there: the project switches them on for Android (tools/android/godot-patches/README.md, "The move
/// to our own engine"). The official 4.7.1 templates carry the patches without a switch and ignore the keys.
/// </summary>
[TestSuite]
public sealed class AndroidEngineSettingsTests
{
    /// <summary>Patches 0009 and 0010 are read once at start, so they have to be in the project, for Android alone.</summary>
    [TestCase]
    public void TheStartupSwitchesAreOnForAndroidOnly()
    {
        string project = Source("../project.godot").Replace("\r\n", "\n");
        string rendering = project[project.IndexOf("[rendering]\n", System.StringComparison.Ordinal)..];
        rendering = rendering[..rendering.IndexOf("\n[", System.StringComparison.Ordinal)];
        foreach (string setting in new[]
                 {
                     "rendering_device/vulkan/shader_code_on_demand",
                     "shader_compiler/shader_cache/save_when_compiled",
                 })
        {
            AssertThat(rendering).OverrideFailureMessage(setting).Contains("\n" + setting + ".android=true\n");
            // The desktop keeps the engine's default: the first trades pipeline creation time for memory, and
            // the second moves the shader cache write, which path tracing shares.
            AssertThat(rendering).OverrideFailureMessage(setting).NotContains("\n" + setting + "=");
        }
    }

    private static string Source(string relative, [System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        System.IO.File.ReadAllText(System.IO.Path.GetFullPath(
            System.IO.Path.Combine(System.IO.Path.GetDirectoryName(here)!, "../../src", relative)));
}
