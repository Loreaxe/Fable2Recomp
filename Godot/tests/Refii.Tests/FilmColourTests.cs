using GdUnit4;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>A story film's picture is written in the colours the canvas stores.</summary>
[TestSuite]
public sealed class FilmColourTests
{
    /// <summary>
    /// The window's canvas holds linear light by default. A film's gamma-coded values written there
    /// unconverted are brightened a second time: its blacks showed as purple blocks (#224).
    /// </summary>
    [TestCase]
    public void TheFilmIsWrittenInTheCanvasColours()
    {
        string shader = RepoSourceHelper.ReadGodotFile("src/Engine/video/bink_yuv.gdshader");
        AssertThat(shader).Contains("linear_target ? to_linear(coded) : coded");
        AssertThat(shader.Contains("source_color", System.StringComparison.Ordinal)).IsFalse();
        string player = RepoSourceHelper.ReadGodotFile("src/game/GameVideo.cs");
        AssertThat(player).Contains("_material.SetShaderParameter(\"linear_target\", GetViewport().UseHdr2D)");
        AssertThat(player).Contains("_embeddedMaterial.SetShaderParameter(\"linear_target\", _embedded.UseHdr2D)");
    }
}
