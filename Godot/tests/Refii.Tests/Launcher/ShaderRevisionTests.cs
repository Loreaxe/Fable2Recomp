namespace Refii.Tests.Launcher;

using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using GdUnit4;
using Refii.Core;
using Refii.Launcher.Shaders;
using static GdUnit4.Assertions;

/// <summary>
/// Classic shaders on a player's disk are built again once when the translator has changed, for a
/// play that draws with them.
/// </summary>
[TestSuite]
public class ShaderRevisionTests
{
    [TestCase]
    public void TheLauncherKnowsTheTranslatorItCameWith()
    {
        string header = File.ReadAllText(Path.Combine(RepoSourceHelper.RepoRoot,
            "src", "shader", "include", "shader", "refii_shader_build.h"));
        Match revision = Regex.Match(header, @"#define REFII_SHADER_TRANSLATOR_REVISION (\d+)");
        AssertThat(revision.Success).IsTrue();
        AssertThat(int.Parse(revision.Groups[1].Value, CultureInfo.InvariantCulture))
            .IsEqual(ShaderBuild.TranslatorRevision);
        AssertThat(header.Contains("REFII_SHADER_TRANSLATOR_REVISION_FILE \"translator_revision.txt\"",
            StringComparison.Ordinal)).IsTrue();
    }

    [TestCase]
    public void OnlyAnOutdatedSetIsBuiltAgainAndOnlyForAClassicPlay()
    {
        string shaders = Path.Combine(Path.GetTempPath(), "refii_shader_revision_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shaders);
        try
        {
            string stamp = Path.Combine(shaders, "translator_revision.txt");
            bool Rebuild(string model = "classic") => ShaderBuild.RebuildBeforePlay(Engine_Title.Fable2, model, shaders);

            // Never built: the player is not made to wait for a set nobody asked for.
            AssertThat(Rebuild()).IsFalse();

            // Built before the stamp existed.
            File.WriteAllText(Path.Combine(shaders, "compile_report.tsv"), "bank\n");
            AssertThat(ShaderBuild.IsOutdated(shaders)).IsTrue();
            AssertThat(Rebuild()).IsTrue();
            AssertThat(Rebuild("modern")).IsFalse();
            AssertThat(ShaderBuild.RebuildBeforePlay(Engine_Title.Fable3, "classic", shaders)).IsFalse();

            File.WriteAllText(stamp, "1\n");
            AssertThat(Rebuild()).IsTrue();

            File.WriteAllText(stamp, ShaderBuild.TranslatorRevision.ToString(CultureInfo.InvariantCulture) + "\n");
            AssertThat(Rebuild()).IsFalse();
        }
        finally
        {
            Directory.Delete(shaders, recursive: true);
        }
    }

    [TestCase]
    public void AFinishedSetTakesTheOldOnesPlaceAndAFailedMoveBringsTheOldOneBack()
    {
        string root = Path.Combine(Path.GetTempPath(), "refii_shader_swap_" + Guid.NewGuid().ToString("N"));
        string shaders = Path.Combine(root, "shaders");
        string staging = ShaderBuild.StagingFor(shaders);
        try
        {
            // The first set: nothing to step aside.
            Directory.CreateDirectory(staging);
            File.WriteAllText(Path.Combine(staging, "compile_report.tsv"), "first");
            AssertThat(ShaderBuild.PutInPlace(staging, shaders)).IsEqual(string.Empty);
            AssertThat(File.ReadAllText(Path.Combine(shaders, "compile_report.tsv"))).IsEqual("first");

            // Nothing was written: the move fails and the set in use stays.
            AssertThat(ShaderBuild.PutInPlace(staging, shaders)).IsNotEqual(string.Empty);
            AssertThat(File.ReadAllText(Path.Combine(shaders, "compile_report.tsv"))).IsEqual("first");

            // A second set replaces the first whole, also over a leftover of an earlier run.
            File.WriteAllText(Path.Combine(shaders, "only_in_first.txt"), string.Empty);
            Directory.CreateDirectory(shaders + ".old");
            Directory.CreateDirectory(staging);
            File.WriteAllText(Path.Combine(staging, "compile_report.tsv"), "second");
            AssertThat(ShaderBuild.PutInPlace(staging, shaders)).IsEqual(string.Empty);
            AssertThat(File.ReadAllText(Path.Combine(shaders, "compile_report.tsv"))).IsEqual("second");
            AssertThat(File.Exists(Path.Combine(shaders, "only_in_first.txt"))).IsFalse();
            AssertThat(Directory.GetDirectories(root).Length).IsEqual(1);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestCase]
    public void TheBuildNeverWritesIntoTheSetInUse()
    {
        string source = RepoSourceHelper.ReadGodotFile("src/launcher/shaders/ShaderBuild.cs");
        AssertThat(source.Contains("string output = StagingFor(OutputDirectory);", StringComparison.Ordinal)).IsTrue();
        AssertThat(source.Contains("Directory.Delete(OutputDirectory", StringComparison.Ordinal)).IsFalse();
    }
}
