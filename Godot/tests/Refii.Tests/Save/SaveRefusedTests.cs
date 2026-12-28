namespace Refii.Tests.Save;

using System.IO;
using System.Collections.Generic;
using GdUnit4;
using static GdUnit4.Assertions;
using Refii.Core;
using Refii.Save;
using Refii.Text;
using Refii.Ui;

/// <summary>
/// A save the disk refused is told to the player: the native kind and the host's are one number, both
/// titles' save writers ask the runtime, and the line is there in every language.
/// </summary>
[TestSuite]
public class SaveRefusedTests
{
	private static string Text(params string[] path)
	{
		string? root = System.AppContext.BaseDirectory;
		while (root is not null && !File.Exists(Path.Combine(root, "Godot", "project.godot")))
		{
			root = Path.GetDirectoryName(root);
		}

		return File.ReadAllText(Path.Combine(root!, Path.Combine(path)));
	}

	[TestCase]
	public void TheWritersOfBothTitlesAskAndTheHostListens()
	{
		AssertThat(Text("src", "runtime", "include", "core", "save_refused.h"))
			.Contains($"kHostSaveRefusedKind = {Engine_SaveRefused.Kind};")
			.Contains($"kHostNewHeroRefusedKind = {Engine_SaveRefused.NewHeroKind};");
		foreach (string hooks in new[]
		{
			Text("Fable2", "src", "vfs", "src", "hooks", "player_state_hooks.cpp"),
			Text("Fable3", "src", "hooks", "src", "mod_events_hooks.cpp"),
		})
		{
			foreach (string writer in new[] { "WritePackage", "WriteHeroPackage" })
			{
				int call = hooks.IndexOf($"  __imp__rex_lhSaveManager_{writer}(ctx, base);", System.StringComparison.Ordinal);
				AssertThat(call).IsGreater(0);
				AssertThat(hooks[(call - 60)..call]).Contains("ForgetRefusals();");
				AssertThat(hooks[call..(call + 220)]).Contains("ReallyWritten(");
			}
		}

		AssertThat(Text("Godot", "src", "Engine", "mods", "Engine_RefiiHost.cs")).Contains("Engine_SaveRefused.Tell(");
	}

	/// <summary>A partner new to Fable 3 whose save cannot be made has no writer that could tell: the create does.</summary>
	[TestCase]
	public void ARefusedNewSaveIsToldInFable3()
	{
		string hooks = Text("Fable3", "src", "hooks", "src", "mod_events_hooks.cpp");
		int call = hooks.IndexOf("  __imp__rex_lhSaveManager_CreateSave(ctx, base);", System.StringComparison.Ordinal);
		AssertThat(call).IsGreater(0);
		AssertThat(hooks[(call - 60)..call]).Contains("ForgetRefusals();");
		AssertThat(hooks[call..(call + 160)]).Contains("RefiiContentTakeSaveFailure()");
	}

	/// <summary>
	/// A package written after a refused create has no SaveUID.bin and cannot be loaded: the writers of both
	/// titles run the create first (core/save_owed_create.h, tools/tests/save_owed_create_test.cpp).
	/// </summary>
	[TestCase]
	public void TheWritersOfBothTitlesMakeUpForARefusedCreateFirst()
	{
		foreach (string hooks in new[]
		{
			Text("Fable2", "src", "vfs", "src", "hooks", "player_state_hooks.cpp"),
			Text("Fable3", "src", "hooks", "src", "mod_events_hooks.cpp"),
		})
		{
			AssertThat(hooks).Contains("REX_EXTERN(rex_lhSaveManager_CreateSave) {");
			foreach (string writer in new[] { "WritePackage", "WriteHeroPackage" })
			{
				int hook = hooks.IndexOf($"REX_EXTERN(rex_lhSaveManager_{writer}) {{", System.StringComparison.Ordinal);
				int call = hooks.IndexOf($"  __imp__rex_lhSaveManager_{writer}(ctx, base);", System.StringComparison.Ordinal);
				AssertThat(hook).IsGreater(0);
				AssertThat(hooks[hook..call]).Contains("!PayOwedCreate(");
			}
		}

		foreach (string config in new[] { "Fable2TU1", "Fable2" })
		{
			AssertThat(Text("Fable2", "versions", config, "refii_config.toml")).Contains("rex_lhSaveManager_CreateSave");
		}
	}

	/// <summary>
	/// Fable 3's hero-only save loads the old save as a second hero and destroys it only when the file opened
	/// (Fable3/src/hooks/src/save_temporary_hero.h, tools/tests/f3_save_temporary_hero_test.cpp): the writer's
	/// hook takes a left one out, told by the entity manager's add and the entity's destroy.
	/// </summary>
	[TestCase]
	public void ARefusedHeroSaveLeavesNoSecondHero()
	{
		string writer = Text("Fable3", "src", "hooks", "src", "mod_events_hooks.cpp");
		int call = writer.IndexOf("  __imp__rex_lhSaveManager_WriteHeroPackage(ctx, base);", System.StringComparison.Ordinal);
		AssertThat(call).IsGreater(0);
		AssertThat(writer[(call - 120)..call]).Contains("t_temporary_hero.Begin();");
		string after = writer[call..writer.IndexOf("RaiseSaveWritten(", call, System.StringComparison.Ordinal)];
		AssertThat(after).Contains("t_temporary_hero.End()");
		AssertThat(after).Contains("rex_lhEntity_Destroy(work, base);");

		string entities = Text("Fable3", "src", "hooks", "src", "mod_lua_hooks.cpp");
		AssertThat(entities[entities.IndexOf("REX_EXTERN(rex_lhEntityManager_Add) {", System.StringComparison.Ordinal)..])
			.Contains("t_temporary_hero.Added(entity, ");
		AssertThat(entities[entities.IndexOf("REX_EXTERN(rex_lhEntity_Destroy) {", System.StringComparison.Ordinal)..])
			.Contains("t_temporary_hero.Destroyed(entity);");
	}

	[TestCase]
	public void TheLinesAreStatedInEveryLanguage()
	{
		foreach (string key in new[] { "REFII_SAVE_REFUSED_TITLE", "REFII_SAVE_REFUSED" })
		{
			string english = Engine_OwnWords.Shared.Get(key, "en-uk")!;
			foreach (string culture in new[] { "fr-fr", "de-de", "it-it", "es-es", "ru-ru", "pl-pl", "cs-cz", "hu-hu", "ja-jp", "ko-kr", "zh-cht" })
			{
				string? line = Engine_OwnWords.Shared.Get(key, culture);
				AssertThat(string.IsNullOrEmpty(line) || line == english).OverrideFailureMessage($"{key} [{culture}]").IsFalse();
			}
		}
	}

	/// <summary>The record as the native side writes it (tools/tests/save_refused_event_test.cpp) to the notice of both titles.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void TheEventPutsTheNoticeUpInBothTitles()
	{
		Engine_Title was = Engine_Title.Active;
		try
		{
			foreach (Engine_Title title in new[] { Engine_Title.Fable2, Engine_Title.Fable3 })
			{
				Engine_Title.Active = title;
				while (Engine_UiHostBoxes.Notice is not null)
				{
					Engine_UiHostBoxes.Dismiss();
				}

				var events = new List<(int Kind, string Fields)>();
				Refii.Host.HostBridge.ReadModEventLines("1008\t\n", events);
				AssertThat(events.Count).IsEqual(1);
				AssertThat(events[0].Kind).IsEqual(Engine_SaveRefused.Kind);
				AssertThat(events[0].Fields).IsEqual(string.Empty);

				// Every refused autosave tells; the player reads it once while it is up.
				Engine_SaveRefused.Tell();
				Engine_SaveRefused.Tell();
				AssertThat(Engine_UiHostBoxes.NoticeSaid.Title).IsEqual(Engine_OwnWords.Say("REFII_SAVE_REFUSED_TITLE"));
				AssertThat(Engine_UiHostBoxes.NoticeSaid.Text).IsEqual(Engine_OwnWords.Say("REFII_SAVE_REFUSED"));
				Engine_UiHostBoxes.Dismiss();
				AssertThat(Engine_UiHostBoxes.Notice).IsNull();

				// The next refusal after it was read tells again.
				Engine_SaveRefused.Tell();
				AssertThat(Engine_UiHostBoxes.Notice).IsNotNull();
				Engine_UiHostBoxes.Dismiss();

				// A new hero's first save says something else: saving again does not help there.
				Engine_SaveRefused.Tell(newHero: true);
				AssertThat(Engine_UiHostBoxes.NoticeSaid.Text).IsEqual(Engine_OwnWords.Say("REFII_NEW_HERO_REFUSED"));
				Engine_UiHostBoxes.Dismiss();
			}
		}
		finally
		{
			Engine_Title.Active = was;
		}
	}
}
