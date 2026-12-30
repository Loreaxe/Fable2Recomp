namespace Refii.Tests.Ui;

using System;
using System.Collections.Generic;
using GdUnit4;
using static GdUnit4.Assertions;
using Refii.Core;
using Refii.Text;
using Refii.Titles.Fable2;
using Refii.Ui;

/// <summary>
/// Player two cannot bring in the hero player one is playing (the owner's rule, 26 Dec 2026). In local co-op
/// that save is left out of player two's list, so a player with one save has nothing to pick: the co-op
/// screen then says why in a message box, in the language in force, and player two joins as a henchman.
/// The rule itself is Fable2/src/vfs/include/core/coop_picker_rule.h (tools/tests/coop_picker_rule_test.cpp).
/// </summary>
[TestSuite]
public class CoopNoOtherSaveTests
{
	private const string Key = "REFII_F2_COOP_NO_OTHER_HERO";

	private static Engine_UiModel.GuiNativeCall Call(string name, params string[] arguments)
	{
		var list = new List<Engine_UiModel.GuiNativeArgument>();
		foreach (string argument in arguments)
		{
			list.Add(new Engine_UiModel.GuiNativeArgument(Engine_UiModel.GuiNativeArgumentKind.String, argument));
		}

		return new Engine_UiModel.GuiNativeCall(name, list);
	}

	private static void Enter() =>
		Engine_UiCoopStated.Enter(Call("@Coop.Enter", "40003000", "0", "1", "0", "0", "0", "0", "0", "1"));

	private static Engine_UiCoopPage.Statements Page() =>
		Engine_UiCoopPage.Compute(Engine_UiCoopStated.Current!.Value, null, "Pat", false);

	private static bool SavePromptShown(Engine_UiCoopPage.Statements page) =>
		page.Active.TryGetValue("Foreground.RightPage.buttons.LoadGroup.LoadButton", out bool button) && button &&
		page.Active.TryGetValue("Foreground.RightPage.buttons.LoadGroup.LoadText", out bool text) && text;

	private static int CountOf(string text, string part)
	{
		int count = 0;
		for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0;
			at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
		{
			count++;
		}

		return count;
	}

	[TestCase]
	public void ThePromptsSayWhenPlayerTwoHasNoOtherSaveToPick()
	{
		Enter();
		Engine_UiCoopStated.Prompt(Call("@Coop.Prompts", "40003000", "0", "0", "0", "1", "1"));
		AssertThat(Engine_UiCoopStated.Current!.Value.Prompt.NoOtherSave).IsTrue();
		Engine_UiCoopStated.Prompt(Call("@Coop.Prompts", "40003000", "0", "0", "0", "1", "0"));
		AssertThat(Engine_UiCoopStated.Current!.Value.Prompt.NoOtherSave).IsFalse();

		// A payload from before the sixth answer states five: it reads as "not stated", never as a throw.
		Engine_UiCoopStated.Prompt(Call("@Coop.Prompts", "40003000", "1", "0", "0", "1"));
		AssertThat(Engine_UiCoopStated.Current!.Value.Prompt.NoOtherSave).IsFalse();
		AssertThat(Engine_UiCoopStated.Current!.Value.Prompt.Source).IsEqual(1);
	}

	[TestCase]
	public void WithNoOtherSaveTheSavePromptStaysSoYCanSayWhy()
	{
		Enter();

		// No save source and nothing said: the game's own page, no save prompt (a player two not allowed a hero).
		Engine_UiCoopStated.Prompt(Call("@Coop.Prompts", "40003000", "0", "0", "0", "1", "0"));
		AssertThat(SavePromptShown(Page())).IsFalse();

		// No save source BECAUSE the only saved hero is player one's: the prompt is offered, Y opens the box.
		Engine_UiCoopStated.Prompt(Call("@Coop.Prompts", "40003000", "0", "0", "0", "1", "1"));
		Engine_UiCoopPage.Statements page = Page();
		AssertThat(SavePromptShown(page)).IsTrue();
		AssertThat(page.Values["Foreground.RightPage.buttons.LoadGroup.LoadText"]).IsEqual("GUI_BUTTONS_SELECT_SAVE");
		AssertThat(page.Slides["Foreground.RightPage.buttons"]).IsEqual(1);

		// Signed in to the shared profile (X) the buttons are the signed-in slide's: with the save prompt (2)
		// while there is something to say, without it (3) when nothing was stated.
		Engine_UiCoopStated.Prompt(Call("@Coop.Prompts", "40003000", "0", "0", "1", "0", "1"));
		AssertThat(Page().Slides["Foreground.RightPage.buttons"]).IsEqual(2);
		Engine_UiCoopStated.Prompt(Call("@Coop.Prompts", "40003000", "0", "0", "1", "0", "0"));
		AssertThat(Page().Slides["Foreground.RightPage.buttons"]).IsEqual(3);
		Engine_UiCoopStated.Prompt(Call("@Coop.Prompts", "40003000", "0", "0", "0", "1", "1"));

		// Once player two has accepted (as a henchman) there is nothing left to ask.
		Engine_UiCoopStated.Accepted(Call("@Coop.Accepted", "40003090", "Foreground.RightPage.", "1"));
		AssertThat(SavePromptShown(Page())).IsFalse();
	}

	[TestCase]
	public void TheBoxSaysOurOwnKeyInTheLanguageInForce()
	{
		Engine_Title was = Engine_Title.Active;
		try
		{
			Engine_Title.Active = Engine_Title.Fable2;
			string english = Engine_OwnWords.Find(Key, "en-uk")!;
			AssertThat(english).Contains("Player Two cannot play the Hero that Player One is playing");
			AssertThat(english).Contains("henchman");

			// The modal's text arrives as the key the box was opened with (`@Modal.Open`), and is said from our
			// own words when the game's book has no such line.
			string told = Engine_UiModalText.Told(Key);
			AssertThat(told).IsEqual(Engine_OwnWords.Say(Key));
			AssertThat(told).IsNotEqual(Key);

			// A game tag keeps going to the game's book alone: with no book here it stays as written.
			AssertThat(Engine_UiModalText.Told("GUI_NO_SAVE_GAMES_WARNING")).IsEqual("GUI_NO_SAVE_GAMES_WARNING");
			AssertThat(Engine_UiModalText.Told("Plain words.")).IsEqual("Plain words.");

			// The book wins where it has the line (a mod's overlay may restate ours).
			AssertThat(Engine_UiModalText.Told(Key, tag => tag == Key ? "A mod's line" : null)).IsEqual("A mod's line");
		}
		finally
		{
			Engine_Title.Active = was;
		}
	}

	[TestCase]
	public void EveryLanguageStatesTheLineInTwoParagraphs()
	{
		Engine_Title was = Engine_Title.Active;
		try
		{
			Engine_Title.Active = Engine_Title.Fable2;
			var seen = new HashSet<string>(StringComparer.Ordinal);
			foreach (string culture in Engine_OwnWords.Cultures)
			{
				string? line = Engine_OwnWords.Find(Key, culture);
				AssertThat(line).OverrideFailureMessage($"{culture} has no line for {Key}").IsNotNull();
				AssertThat(CountOf(line!, "\n\n")).OverrideFailureMessage($"{culture}: the reason, then what happens").IsEqual(1);
				AssertThat(line!.Contains("{0}", StringComparison.Ordinal)).IsFalse();
				seen.Add(line);
			}

			// sk-sk says the Czech (the books' own practice); every other language has its own line.
			AssertThat(seen.Count).IsEqual(Engine_OwnWords.Cultures.Count - 1);
		}
		finally
		{
			Engine_Title.Active = was;
		}
	}

	[TestCase]
	public void TheGuestOpensTheBoxWithTheKeyTheWordsState()
	{
		string rule = RepoSourceHelper.ReadRepoFile("Fable2/src/vfs/include/core/coop_picker_rule.h");
		AssertThat(rule.Contains("kNoOtherSaveText[] = \"" + Key + "\";", StringComparison.Ordinal)).IsTrue();
		AssertThat(rule.Contains("kNoSaveBoxKind = 2u;", StringComparison.Ordinal)).IsTrue();
		AssertThat(rule.Contains("kNoSaveBoxId = 40u;", StringComparison.Ordinal)).IsTrue();

		string screen = RepoSourceHelper.ReadRepoFile("Fable2/src/vfs/src/hooks/gui_screen_stub_coop.cpp");
		// The box is opened on both of Y's dead ends, and the prompt writer states the sixth answer.
		AssertThat(CountOf(screen, "NoOtherSaveBox(ctx, base, s);")).IsEqual(2);
		AssertThat(screen.Contains("refii::cooppicker::kNoOtherSaveText", StringComparison.Ordinal)).IsTrue();
		AssertThat(screen.Contains("Bit(ask), Bit(no_other)});", StringComparison.Ordinal)).IsTrue();
	}

	[TestCase]
	public void TheGamesCountOfPlayerOnesSavesIsMadeWithTheSaveInPlay()
	{
		// One hook on the count in both builds; inside the co-op listing it lifts the omission, so "more than
		// one save" still means the one in play and another.
		const string hook = "rex_lhSaveManager_CountSavedGamesOnDevice";
		string tu1 = RepoSourceHelper.ReadRepoFile("Fable2/versions/Fable2TU1/refii_config.toml");
		string disc = RepoSourceHelper.ReadRepoFile("Fable2/versions/Fable2/refii_config.toml");
		AssertThat(tu1.Contains("\n0x824431E8 = { name = \"" + hook + "\" }\n", StringComparison.Ordinal)).IsTrue();
		AssertThat(disc.Contains("\n0x824E68C8 = { name = \"" + hook + "\" }\n", StringComparison.Ordinal)).IsTrue();

		// What the count answers inside and outside a listing is run, not read: the hook is the rule's
		// CountInListing (core/coop_picker_rule.h), which tools/tests/coop_picker_rule_test.cpp runs against a
		// stand-in device. Here only that the hook is that function and nothing beside it.
		string hooks = RepoSourceHelper.ReadRepoFile("Fable2/src/vfs/src/hooks/player_state_hooks.cpp");
		int at = hooks.IndexOf("\nREX_EXTERN(" + hook + ") {", StringComparison.Ordinal);
		AssertThat(at).OverrideFailureMessage("player_state_hooks.cpp does not define the count's hook").IsGreater(0);
		string body = hooks[at..hooks.IndexOf("\n}\n", at, StringComparison.Ordinal)];
		AssertThat(CountOf(body, "refii::cooppicker::CountInListing(")).IsEqual(1);
		AssertThat(CountOf(body, "__imp__" + hook + "(ctx, base);")).IsEqual(1);
		AssertThat(CountOf(body, "RefiiContentListingOmit(")).IsEqual(1);
	}

	[TestCase]
	public void OpenedAgainWithPlayerTwoInAsAHenchmanNothingIsOffered()
	{
		// First visit, one save: the listing found no other save, the prompt is offered.
		Enter();
		Engine_UiCoopStated.Prompt(Call("@Coop.Prompts", "40003000", "0", "0", "0", "1", "1"));
		AssertThat(SavePromptShown(Page())).IsTrue();
		Engine_UiCoopStated.Exit(Call("@Coop.Exit", "40003000"));

		// Second visit of the same screen: player two is present and not a hero, so the screen lists nothing
		// and the guest, having forgotten the first visit's listing, states no "no other save" in the prompts
		// its enter writes (the enter itself does not clear the prompts: its writer states them after it).
		// Nothing of the first visit is left on the page: no save prompt.
		Engine_UiCoopStated.Enter(Call("@Coop.Enter", "40003000", "0", "1", "0", "0", "0", "0", "0", "1"));
		Engine_UiCoopStated.Prompt(Call("@Coop.Prompts", "40003000", "0", "0", "0", "0", "0"));
		AssertThat(Engine_UiCoopStated.Current!.Value.Prompt.NoOtherSave).IsFalse();
		AssertThat(SavePromptShown(Page())).IsFalse();
	}

	[TestCase]
	public void TheListingOnRecordIsForgottenWhenTheScreenIsEnteredAndLeft()
	{
		// The record's own behaviour is run in tools/tests/coop_picker_rule_test.cpp (Record). Here: the screen
		// forgets at its enter BEFORE the listing it may make and before the prompts are written, and at its
		// exit; and the hooks keep the record in the rule's Record, with no second copy beside it.
		string screen = RepoSourceHelper.ReadRepoFile("Fable2/src/vfs/src/hooks/gui_screen_stub_coop.cpp");
		string enter = Body(screen, "rex_lhGuiCoopScreen_OnEnter");
		int forgot = enter.IndexOf("refii::vfs::CoopPickerForget();", StringComparison.Ordinal);
		int listed = enter.IndexOf("rex_lhGuiCoopScreen_ListPickerSaves(list, base);", StringComparison.Ordinal);
		int written = enter.IndexOf("WriteButtons(ctx, base, h);", StringComparison.Ordinal);
		AssertThat(forgot).IsGreater(0);
		AssertThat(listed).IsGreater(forgot);
		AssertThat(written).IsGreater(listed);
		AssertThat(CountOf(Body(screen, "rex_lhGuiCoopScreen_OnExit"), "refii::vfs::CoopPickerForget();")).IsEqual(1);

		string hooks = RepoSourceHelper.ReadRepoFile("Fable2/src/vfs/src/hooks/player_state_hooks.cpp");
		AssertThat(hooks.Contains("refii::cooppicker::Record g_listed;", StringComparison.Ordinal)).IsTrue();
		AssertThat(hooks.Contains("void CoopPickerForget() { g_listed.Forget(); }", StringComparison.Ordinal)).IsTrue();
		AssertThat(hooks.Contains("{ return g_listed.OfferFor(screen); }", StringComparison.Ordinal)).IsTrue();
		AssertThat(hooks.Contains("g_listed_screen", StringComparison.Ordinal)).IsFalse();
	}

	[TestCase]
	public void ASaveChosenOnAnEarlierVisitIsNotCarriedIntoTheNext()
	{
		// The name at SaveMgr+4 outlives a visit in the original. With no player two on the screen it is cleared
		// when the screen is entered, before the listing, before an online joiner's played save is waited for
		// and before the prompts say whether a save is chosen; with player two present it is left alone.
		string screen = RepoSourceHelper.ReadRepoFile("Fable2/src/vfs/src/hooks/gui_screen_stub_coop.cpp");
		string enter = Body(screen, "rex_lhGuiCoopScreen_OnEnter");
		const string cleared = "if (refii::GuestByte(base, h + 297u) == 0u) {\n    ClearChosenSave(ctx, base, s);\n  }";
		AssertThat(CountOf(enter, "ClearChosenSave(")).IsEqual(1);
		int at = enter.IndexOf(cleared, StringComparison.Ordinal);
		AssertThat(at).OverrideFailureMessage("not cleared on player two's absence").IsGreater(0);
		AssertThat(enter.IndexOf("rex_lhGuiCoopScreen_ListPickerSaves(list, base);", StringComparison.Ordinal)).IsGreater(at);
		AssertThat(enter.IndexOf("g_played_save_screen = joiner ? h : 0u;", StringComparison.Ordinal)).IsGreater(at);
		AssertThat(enter.IndexOf("WriteButtons(ctx, base, h);", StringComparison.Ordinal)).IsGreater(at);
	}

	[TestCase]
	public void AJoinerWhoseHeroIsAcrossWithNoSaveChosenIsNotJustReady()
	{
		// "Hero ready" beside no chosen save hid that the visit is written into no save (#203).
		const string none = "REFII_F2_COOP_NO_SAVE_CHOSEN";
		Engine_Title was = Engine_Title.Active;
		try
		{
			Engine_Title.Active = Engine_Title.Fable2;
			AssertThat(GameUi.JoinerHeroAcross(saveChosen: true)).IsEqual("Hero ready");
			AssertThat(GameUi.JoinerHeroAcross(saveChosen: false)).IsEqual(Engine_OwnWords.Say(none));
			AssertThat(GameUi.JoinerHeroAcross(saveChosen: false)).IsNotEqual(none);
			AssertThat(Engine_OwnWords.Find(none, "en-uk"))
				.IsEqual("No save: gains are not kept");

			var seen = new HashSet<string>(StringComparer.Ordinal);
			foreach (string culture in Engine_OwnWords.Cultures)
			{
				string? line = Engine_OwnWords.Find(none, culture);
				AssertThat(line).OverrideFailureMessage($"{culture} has no line for {none}").IsNotNull();
				// The page draws one line and cuts it at its edge: a longer first wording lost its second half.
				AssertThat(line!.Length).OverrideFailureMessage($"{culture}'s line does not fit the page").IsLess(30);
				seen.Add(line);
			}

			AssertThat(seen.Count).IsEqual(Engine_OwnWords.Cultures.Count - 1);
		}
		finally
		{
			Engine_Title.Active = was;
		}

		// The page's line asks the chosen save the screen's prompts state, on the joiner's own page.
		string ui = RepoSourceHelper.ReadRepoFile("Godot/src/Titles/Fable2/game/GameUi.cs");
		AssertThat(ui.Contains("playerTwo ? JoinerHeroAcross(Engine_UiCoopStated.Current?.Prompt.SaveChosen ?? false)",
			StringComparison.Ordinal)).IsTrue();
	}

	private static string Body(string source, string hook)
	{
		int at = source.IndexOf("\nREX_EXTERN(" + hook + ") {", StringComparison.Ordinal);
		AssertThat(at).OverrideFailureMessage($"no hook {hook}").IsGreater(0);
		return source[at..source.IndexOf("\n}\n", at, StringComparison.Ordinal)];
	}
}
