namespace Refii.Tests.Ui;

using System.Collections.Generic;
using System.Reflection;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using Refii.Titles.Fable2;
using Refii.Titles.Fable3;
using Refii.Ui;

/// <summary>
/// What the host draws or asks over a running game goes when the game is left: the pause book's
/// banner ("Player 2 Paused"), the questions between two players and the game's own questions. Left
/// up, the banner stood over the title and a question took the title's pad.
/// </summary>
[TestSuite]
public class LeftGameBoxesTests
{
	private const uint PauseAddress = 0x1000u;

	private static FieldInfo Field(string name) =>
		typeof(GameUi).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

	private static void Call(GameUi ui, string name, params object[] with) =>
		typeof(GameUi).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(ui, with);

	private static Node3D RaiseBanner(GameUi ui)
	{
		var banner = new Node3D { Visible = true };
		Field("_pauseBanner").SetValue(ui, banner);
		Field("_pauseTreeUp").SetValue(ui, true);
		return banner;
	}

	[BeforeTest]
	public void NoQuestionStandsBefore() => AnswerAll();

	[AfterTest]
	public void NoQuestionStandsAfter() => AnswerAll();

	private static void AnswerAll()
	{
		for (int i = 0; i < 32 && Engine_UiHostBoxes.Question is not null; ++i)
		{
			Engine_UiHostBoxes.Answer(false);
		}
	}

	[TestCase]
	[RequireGodotRuntime]
	public void TheBannerGoesWithThePauseBook()
	{
		var ui = new GameUi();
		Node3D banner = RaiseBanner(ui);
		var drawn = (Dictionary<uint, Engine_UiDrawnPresentation>)Field("_drawn").GetValue(ui)!;
		drawn[PauseAddress] = new Engine_UiDrawnPresentation { Name = "pausemainmenu", Node = new Node3D() };
		try
		{
			Call(ui, "Retire", PauseAddress, "test");
			AssertThat(drawn.Count).IsEqual(0);
			AssertThat(banner.Visible).IsFalse();
		}
		finally
		{
			banner.Free();
			ui.Free();
		}
	}

	[TestCase]
	[RequireGodotRuntime]
	public void LeavingTheGameTakesTheBannerAndTheGamesQuestions()
	{
		var ui = new GameUi();
		Node3D banner = RaiseBanner(ui);
		try
		{
			Engine_UiHostBoxes.Ask("partner", () => { }, null, "consent:7");
			Engine_UiHostBoxes.Ask("a mod's own", () => { }, null, "mod:one");
			Call(ui, "LeaveGame");
			AssertThat(banner.Visible).IsFalse();
			AssertThat(Engine_UiHostBoxes.Question).IsEqual("a mod's own");
		}
		finally
		{
			banner.Free();
			ui.Free();
		}
	}

	[TestCase]
	[RequireGodotRuntime]
	public void EveryGameQuestionIsWithdrawnUnansweredAndTheOthersKeepTheirTurn()
	{
		int answered = 0;
		void Ask(string key) => Engine_UiHostBoxes.Ask(key, () => ++answered, () => ++answered, key);

		Ask("joinask:1");
		Ask("mod:one");
		foreach (string key in new[]
		{
			"consent:1", "gamercard:2", "modsync", "property:repairall", "partner:propose", "ability:unlearn",
		})
		{
			Ask(key);
		}

		Ask("mod:two");
		Engine_UiHostBoxes.WithdrawStartingWith(GameUi.GameQuestionKeys);

		AssertThat(answered).IsEqual(0);
		AssertThat(Engine_UiHostBoxes.Question).IsEqual("mod:one");
		Engine_UiHostBoxes.Answer(false);
		AssertThat(Engine_UiHostBoxes.Question).IsEqual("mod:two");
		Engine_UiHostBoxes.Answer(false);
		AssertThat(Engine_UiHostBoxes.Question).IsNull();
	}

	[TestCase]
	public void AQuestionWithoutAPartnerIsSettled()
	{
		// A script's question, unanswered: nobody objects in play, nothing goes on once the game was left.
		AssertThat(GameUi.ConsentWithoutPartner(false, false, -1, leftGame: false) == true).IsTrue();
		AssertThat(GameUi.ConsentWithoutPartner(false, false, -1, leftGame: true) == false).IsTrue();
		// An answer already given stands.
		AssertThat(GameUi.ConsentWithoutPartner(false, false, 0, leftGame: false) == false).IsTrue();
		AssertThat(GameUi.ConsentWithoutPartner(false, false, 1, leftGame: true) == true).IsTrue();
		// The peer's own question and a partnership have nobody to tell.
		AssertThat(GameUi.ConsentWithoutPartner(true, false, -1, leftGame: false) is null).IsTrue();
		AssertThat(GameUi.ConsentWithoutPartner(false, true, 1, leftGame: false) is null).IsTrue();
	}

	[TestCase]
	public void NoticesOfTheLeftGameAreNotToldInTheNext()
	{
		var notices = new Engine_UiCoopNotices();
		notices.LocalCoop(true, false, told: true);
		notices.Tick(0.0, string.Empty, inGame: false);
		AssertThat(notices.Tick(10.0, string.Empty, inGame: true)).IsNull();
	}

	[TestCase]
	public void TheFable3GamerCardGoesOnTheEdgeOnly()
	{
		AssertThat(Fable3GamerCard.LeavesWithGame(true, false)).IsTrue();
		AssertThat(Fable3GamerCard.LeavesWithGame(true, true)).IsFalse();
		AssertThat(Fable3GamerCard.LeavesWithGame(false, false)).IsFalse();
		AssertThat(Fable3GamerCard.LeavesWithGame(false, true)).IsFalse();
	}
}
