using System;
using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Godot;
using Refii.Core;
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

	private static string? Note(Dictionary<string, string> values, int card, string size = "1280x720", Engine_Title? title = null)
	{
		values["display_resolution"] = size;
		return CardMemoryNote.For(title ?? Engine_Title.Fable2, values, card);
	}

	[TestCase]
	public void TheNoteSaysWhatToChooseInstead()
	{
		AssertThat(Note(Look("classic_window"), 4096)!).Contains("Fable 2 needs about 4.2 GB at 1280x720 (an estimate)")
			.Contains("Your card has 4 GB").Contains("choose Modern (Fable)");
		AssertThat(Note(Look("traced"), 4096)!).Contains("turn Path Tracing off");
		AssertThat(Note(Look("modern", "full"), 4096)!).Contains("set Texture Size to Small")
			.Contains("about 3.9 GB at 1280x720. "); // measured
		AssertThat(Note(Look("modern"), 2048)!).Contains("Low preset");
	}

	/// <summary>Classic Godot loads the ground as it loads everything else, so Small takes the enhancement from it too.</summary>
	[TestCase]
	public void TheTextureSizeSaysThatItReachesTheGroundInClassicGodot()
	{
		AssertThat(RuntimeCVarSet.TryGet(Engine_TextureBudget.Key, out RuntimeCVarDefinition? size)).IsTrue();
		AssertThat(size!.Description).Contains("in Classic Godot that includes the ground");
	}

	[TestCase]
	public void NoNoteWhereItFitsOrTheCardIsNotKnown()
	{
		foreach (Engine_Title title in new[] { Engine_Title.Fable2, Engine_Title.Fable3 })
		{
			AssertThat(Note(Look("modern"), 4096, title: title) is null).IsTrue();
			foreach (string look in new[] { "modern", "classic_window", "traced" })
			{
				AssertThat(Note(Look(look), 0, "3840x2160", title) is null).IsTrue();
				AssertThat(Note(Look(look), 6144, title: title) is null).IsTrue();
				AssertThat(Note(Look(look), 8176, "3840x2160", title) is null).IsTrue();
			}
		}
	}

	[TestCase]
	public void TheChosenResolutionCounts()
	{
		AssertThat(Note(Look("modern"), 4096, "1920x1080")!).Contains("at 1920x1080 (an estimate)").Contains("Low preset");
		AssertThat(Note(Look("modern"), 4096, "2560x1440")!).Contains("at 2560x1440");

		// What the line advises makes it go away.
		Dictionary<string, string> scaled = Look("modern");
		scaled["render_scale_percent"] = "60";
		AssertThat(Note(scaled, 4096, "1920x1080") is null).IsTrue();

		// The scene as large as the screen, by the player's wish; otherwise it keeps to the chosen size.
		Dictionary<string, string> values = Look("modern");
		values["fullscreen"] = "true";
		values["display_resolution"] = "native";
		AssertThat(CardMemoryNote.For(Engine_Title.Fable2, values, 4096, new Vector2I(1920, 1080))!).Contains("at 1920x1080");
		values["display_resolution"] = "1280x720";
		AssertThat(CardMemoryNote.For(Engine_Title.Fable2, values, 4096, new Vector2I(1920, 1080)) is null).IsTrue();
	}

	[TestCase]
	public void Fable3IsNotGivenFable2sNumber()
	{
		string note = Note(Look("classic_window"), 4096, title: Engine_Title.Fable3)!;
		AssertThat(note).Contains("Fable 3 needs less than Fable 2, but how much has not been measured yet")
			.Contains("choose Modern (Fable)").NotContains("about");
		// With textures as shipped it was measured.
		Dictionary<string, string> plain = Look("classic_window");
		plain["texture_upscaling_enabled"] = "false";
		AssertThat(Note(plain, 4096, title: Engine_Title.Fable3) is null).IsTrue();
		AssertThat(Note(plain, 3072, title: Engine_Title.Fable3)!).Contains("Fable 3 needs about 2.7 GB at 1280x720. ");
	}

	[TestCase]
	public void TheHiddenTexturesSettingIsOffered()
	{
		RuntimeCVarDefinition definition = RuntimeCVarsGodot.Definitions.Single(d => d.Name == Engine_SceneTextureRest.Key);
		AssertThat(definition.DefaultValue).IsEqual("auto");
		AssertThat(SettingMetadata.IsSceneOnly(definition)).IsFalse();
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
