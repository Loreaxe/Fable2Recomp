using System;
using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Refii.Launcher.Core;
using Refii.Textures;
using static GdUnit4.Assertions;

namespace Refii.Tests.Launcher;

/// <summary>The launcher's line about a graphics card that may be too small, and the texture size setting.</summary>
[TestSuite]
public sealed class CardMemoryNoteTests
{
	private static Dictionary<string, string> Look(string look, string size = "auto") => new(StringComparer.Ordinal)
	{
		[Refii.ClassicWindow.Engine_ClassicWindow.Key] = look == "classic_window" ? "true" : "false",
		[Refii.Lighting.Engine_RayTracing.ModeKey] = look == "traced" ? "path" : "off",
		["lighting_model"] = "modern",
		[Engine_TextureBudget.Key] = size,
	};

	[TestCase]
	public void TheNoteSaysWhatToChooseInstead()
	{
		AssertThat(CardMemoryNote.For(Look("classic_window"), 4096)!).Contains("4.2 GB in Fable 2")
			.Contains("Your card has 4 GB").Contains("choose Modern (Fable)");
		AssertThat(CardMemoryNote.For(Look("traced"), 4096)!).Contains("turn Path Tracing off");
		AssertThat(CardMemoryNote.For(Look("modern", "full"), 4096)!).Contains("set Texture Size to Small");
		AssertThat(CardMemoryNote.For(Look("modern"), 2048)!).Contains("Low preset");
	}

	[TestCase]
	public void NoNoteWhereItFitsOrTheCardIsNotKnown()
	{
		AssertThat(CardMemoryNote.For(Look("modern"), 4096) is null).IsTrue();
		foreach (string look in new[] { "modern", "classic_window", "traced" })
		{
			AssertThat(CardMemoryNote.For(Look(look), 0) is null).IsTrue();
			AssertThat(CardMemoryNote.For(Look(look), 6144) is null).IsTrue();
			AssertThat(CardMemoryNote.For(Look(look), 8192) is null).IsTrue();
			AssertThat(CardMemoryNote.For(Look(look), 8176) is null).IsTrue();
		}
	}

	[TestCase]
	public void TheSettingIsOfferedAndWorksBehindTheClassicPicture()
	{
		RuntimeCVarDefinition definition = RuntimeCVarsGodot.Definitions.Single(d => d.Name == Engine_TextureBudget.Key);
		AssertThat(definition.DefaultValue).IsEqual("auto");
		AssertThat(definition.ApplyTiming == SettingApplyTiming.NextLaunch).IsTrue();
		AssertThat(SettingMetadata.IsSceneOnly(definition)).IsFalse();
		AssertThat(SettingMetadata.Classify(definition).Label).IsEqual("Texture Size");
	}
}
