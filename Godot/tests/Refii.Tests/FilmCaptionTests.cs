using System.Threading.Tasks;
using GdUnit4;
using Godot;
using Refii.Video;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>A story film's caption stays inside the picture, and its picture is written in the colours the canvas stores.</summary>
[TestSuite]
public sealed class FilmCaptionTests
{
    /// <summary>The line GitHub #224 shows running off both sides, a longer one, and one without spaces.</summary>
    private static readonly string[] Lines =
    {
        "Trovò conforto accarezzando il cagnolino e si sentì pronto a compiere i primi passi di una nuova vita.",
        "Der Held fand Trost darin, den kleinen Hund zu streicheln, und fühlte sich bereit, die ersten Schritte in ein " +
            "neues Leben zu gehen, weit weg von den Straßen, auf denen alles begonnen hatte, und ohne jede Reue.",
        "英雄は子犬をなでて心を慰め、新しい人生への第一歩を踏み出す準備ができたと感じたのであった。そして長い冬が終わりを告げ、遠い城の影が静かに見守っていた。",
    };

    [TestCase(1280, 720)]
    [TestCase(1846, 1036)]
    [TestCase(1024, 768)]
    [TestCase(3440, 1440)]
    [TestCase(720, 1280)]
    [RequireGodotRuntime]
    public async Task ALongLineIsLaidInRowsInsideThePicture(int width, int height)
    {
        var window = new Vector2(width, height);
        var viewport = new SubViewport { Size = new Vector2I(width, height) };
        Label caption = Engine_FilmCaption.Create();
        viewport.AddChild(caption);
        var tree = (SceneTree)Godot.Engine.GetMainLoop();
        tree.Root.AddChild(viewport);
        try
        {
            foreach (string line in Lines)
            {
                Engine_FilmCaption.Lay(caption, window);
                caption.Text = line;
                caption.Visible = true;
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                Font font = caption.GetThemeFont("font");
                int size = caption.GetThemeFontSize("font_size");
                bool fits = font.GetStringSize(line, HorizontalAlignment.Left, -1, size).X <= Engine_FilmCaption.RowWidth(window);
                Rect2 rect = caption.GetGlobalRect();
                AssertThat(rect.Position.X).IsGreaterEqual(0f);
                AssertThat(rect.End.X).IsLessEqual((float)width);
                AssertThat(rect.Position.Y).IsGreaterEqual(-0.5f);
                AssertThat(rect.End.Y).IsLessEqual((height * 0.875f) + 0.5f);
                AssertThat(caption.GetLineCount() > 1).IsEqual(!fits);
            }
        }
        finally
        {
            viewport.QueueFree();
        }
    }

    [TestCase]
    public void AShortLineKeepsTheOriginalSizeAndFoot()
    {
        AssertThat(Engine_FilmCaption.FontSize(new Vector2(1280, 720))).IsEqual(28);
        AssertThat(Engine_FilmCaption.RowWidth(new Vector2(1280, 720))).IsLessEqual(1280f * Engine_FilmCaption.WidthShare);
        AssertThat(Engine_FilmCaption.RowWidth(new Vector2(3440, 1440))).IsEqual(Engine_FilmCaption.RowEms * 56f);
    }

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
