namespace Refii.Tests.Launcher;

using System;
using System.Collections.Generic;
using System.IO;
using GdUnit4;
using Refii.Launcher.Core;
using static GdUnit4.Assertions;

/// <summary>
/// ONE SPELLING IN ONE FILE. The launcher reads and writes <c>rexnet</c>; a file may also hold
/// <c>rexnet.enabled</c> or a <c>[rexnet]</c> table, and TOML cannot hold both. The game's side of the
/// same rule is tested in src/runtime/tests/p0_runtime_test.cpp (TestTheOnlineSwitchInEveryFile).
/// </summary>
[TestSuite]
public class RexNetSpellingTests
{
	[TestCase]
	public void AFileWithTheOldSpellingAloneKeepsItsBytes()
	{
		foreach (string text in new[]
		{
			"", "\n", "vsync = false\n", "rexnet = false # mine\r\nvsync = false", "[mods]\nrexnet.enabled = true\n",
			"# rexnet.enabled = false\nrexnet = true\nrexnet_bootstrap = \"none\"\n",
		})
		{
			AssertThat(RexNetSpelling.Merge(text)).IsEqual(text);
		}
	}

	[TestCase]
	public void AnyOffWins_InEveryMix()
	{
		foreach (string old in new[] { "false", "true" })
		{
			foreach (string made in new[] { "false", "true" })
			{
				string line = $"rexnet = {old}\n";
				string dotted = $"rexnet.enabled = {made}\n";
				string table = $"[rexnet]\nenabled = {made}\n";
				string wanted = old == "true" && made == "true" ? "rexnet = true\n" : "rexnet = false\n";
				AssertThat(RexNetSpelling.Merge(line + "a = 1\n" + dotted)).IsEqual(wanted + "a = 1\n");
				AssertThat(RexNetSpelling.Merge(dotted + "a = 1\n" + line)).IsEqual("a = 1\n" + wanted);
				AssertThat(RexNetSpelling.Merge(line + "a = 1\n" + table)).IsEqual(wanted + "a = 1\n");
				AssertThat(RexNetSpelling.Merge("a = 1\n" + table)).IsEqual($"a = 1\nrexnet = {made}\n");
				AssertThat(RexNetSpelling.Merge(line + $"rexnet = {made}\n")).IsEqual(wanted);
			}
		}
	}

	[TestCase]
	public void TheOtherSettingsComeAlong_AndEveryOtherLineKeepsItsBytes()
	{
		AssertThat(RexNetSpelling.Merge(
			"# mine\r\nrexnet = true # play\r\nvsync =  false\t# keep\r\n\r\n[rexnet]\r\nenabled = false\r\n" +
			"bootstrap = \"none\" # nobody\r\n[mods]\r\nrexnet = true\r\n"))
			.IsEqual("# mine\r\nrexnet = false # play\r\nvsync =  false\t# keep\r\n\r\n" +
				"rexnet_bootstrap = \"none\" # nobody\r\n[mods]\r\nrexnet = true\r\n");
	}

	/// <summary>The panel shows the "off" of the new spelling, and saving any setting leaves one spelling.</summary>
	[TestCase]
	public void TheLauncherShowsTheNewSpelling_AndNeverWritesBoth()
	{
		foreach (string text in new[]
		{
			"rexnet.enabled = false\nvsync = false\n", "vsync = false\n[rexnet]\nenabled = false\n",
			"rexnet = true\nvsync = false\n[rexnet]\nenabled = false\n",
		})
		{
			string file = Path.Combine(Refii.Tests.TestTemp.Root, "refii_rexnet_" + Guid.NewGuid().ToString("N") + ".toml");
			try
			{
				File.WriteAllText(file, text);
				SortedDictionary<string, string> read = RuntimeConfig.ReadValues(file);
				AssertThat(read.GetValueOrDefault("rexnet")).IsEqual("false");
				AssertThat(read.GetValueOrDefault("vsync")).IsEqual("false");
				AssertThat(File.ReadAllText(file)).IsEqual(text);

				var other = new Dictionary<string, string> { ["log_level"] = "debug" };
				AssertThat(RuntimeConfig.EditValues(file, other, Array.Empty<string>(), out string error)).OverrideFailureMessage("the edit failed: " + error).IsTrue();
				AssertThat(RexNetLines(file)).IsEqual("rexnet = false");

				// The player turns it on in the panel: that is the one word left in the file.
				var on = new Dictionary<string, string> { ["rexnet"] = "true" };
				AssertThat(RuntimeConfig.EditValues(file, on, Array.Empty<string>(), out error)).OverrideFailureMessage("the edit failed: " + error).IsTrue();
				AssertThat(RexNetLines(file)).IsEqual("rexnet = true");
				AssertThat(RuntimeConfig.ReadValues(file).GetValueOrDefault("vsync")).IsEqual("false");
			}
			finally
			{
				File.Delete(file);
			}
		}
	}

	private static string RexNetLines(string file) =>
		string.Join("|", Array.FindAll(File.ReadAllText(file).Split('\n'),
			line => line.Contains("rexnet", StringComparison.Ordinal) || line.StartsWith("enabled", StringComparison.Ordinal)));
}
