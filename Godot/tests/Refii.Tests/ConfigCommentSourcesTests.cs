namespace Refii.Tests;

using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>
/// The four builds' hook configs say, in their comments, which source file answers a row. A file that
/// was moved or renamed leaves the comment pointing at nothing, and the next reader looks for a hook
/// that is somewhere else. Every source file a config comment names must be in the tree.
/// </summary>
[TestSuite]
public sealed class ConfigCommentSourcesTests
{
    private static readonly Regex NamedSource = new(
        @"(?<![\w/.])((?:Fable2|Fable3|src|Godot)/[\w./-]+\.(?:cpp|h|cs|inc))", RegexOptions.Compiled);

    /// <summary>The source files the config's comments name that are not in the tree, with their lines.</summary>
    internal static List<string> MissingSources(string config, string repoRoot)
    {
        var missing = new List<string>();
        string[] lines = config.Split('\n');
        for (int at = 0; at < lines.Length; at++)
        {
            int comment = lines[at].IndexOf('#');
            if (comment < 0)
            {
                continue;
            }

            foreach (Match named in NamedSource.Matches(lines[at][comment..]))
            {
                string path = named.Groups[1].Value;
                if (!File.Exists(Path.Combine(repoRoot, path.Replace('/', Path.DirectorySeparatorChar))))
                {
                    missing.Add($"line {at + 1}: {path}");
                }
            }
        }

        return missing;
    }

    [TestCase("Fable2/versions/Fable2/refii_config.toml")]
    [TestCase("Fable2/versions/Fable2TU1/refii_config.toml")]
    [TestCase("Fable3/versions/Fable3/refiii_config.toml")]
    [TestCase("Fable3/versions/Fable3TU3/refiii_config.toml")]
    public void EverySourceAConfigCommentNamesIsInTheTree(string config)
    {
        List<string> missing = MissingSources(RepoSourceHelper.ReadRepoFile(config), RepoSourceHelper.RepoRoot);
        AssertThat(string.Join("; ", missing)).OverrideFailureMessage($"{config} names missing sources: {string.Join("; ", missing)}")
            .IsEqual(string.Empty);
    }

    /// <summary>The check itself: a named file that is not there is reported, one that is there is not.</summary>
    [TestCase]
    public void AMissingSourceIsReportedWithItsLine()
    {
        const string config = "[functions]\n# Godot/project.godot is no source; Fable3/src/hooks/src/pc_extras.cpp is.\n" +
            "0x1 = { name = \"a\" } # Fable3/src/hooks/src/no_such_file.cpp\n";
        List<string> missing = MissingSources(config, RepoSourceHelper.RepoRoot);
        AssertThat(missing.Count).IsEqual(1);
        AssertThat(missing[0]).IsEqual("line 3: Fable3/src/hooks/src/no_such_file.cpp");
    }
}
