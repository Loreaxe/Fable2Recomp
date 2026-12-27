namespace Refii.Tests.Titles;

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using GdUnit4;
using static GdUnit4.Assertions;
using Refii.Core;
using Refii.Text;
using Refii.Titles.Fable3;
using Probe = Refii.Titles.Fable3.Fable3ScreenModel.Probe;

/// <summary>
/// Fable 3's quit to the desktop (Fable3QuitToDesktop): X on the save menu's quitting rows, with the latch
/// that ends the app when the splash comes back, and B on the splash.
/// </summary>
[TestSuite]
public class Fable3QuitToDesktopTests
{
	private const uint B = 0x2000u;
	private const int Prompt = Fable3QuitToDesktop.SplashPrompt;

	private static string FileText(string repoPath, [CallerFilePath] string source = "") =>
		File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "../../../..", repoPath))).Replace("\r\n", "\n");

	private static string Resolve(string tag) => tag;

	private const string Yes = "box:1:40AB1AC0:yes";
	private Engine_Title _was = Engine_Title.Fable2;

	[BeforeTest]
	public void NothingArmed()
	{
		_was = Engine_Title.Active;
		Engine_Title.Active = Engine_Title.Fable3;
		Fable3QuitToDesktop.Reset();
	}

	[AfterTest]
	public void NothingLeftArmed()
	{
		Fable3QuitToDesktop.Reset();
		Engine_Title.Active = _was;
	}

	/// <summary>The save menu standing for <paramref name="seconds"/> at 60 frames a second; true when the latch was dropped.</summary>
	private static bool Menu(double seconds, bool box = false, bool leaving = false, uint pressed = 0u)
	{
		bool dropped = false;
		for (double at = 0.0; at < seconds; at += 1.0 / 60.0)
		{
			dropped |= Fable3QuitToDesktop.WatchSaveMenu(1.0 / 60.0, pressed, box, leaving);
			AssertThat(Fable3QuitToDesktop.Step(1.0 / 60.0, splashUp: false)).IsFalse();
		}

		return dropped;
	}

	/// <summary>X on Save and Quit, the guest's question read for a while.</summary>
	private static void AskedToSaveAndQuit()
	{
		Fable3QuitToDesktop.TakeSaveMenuX(1, true, Fable3ActingPlayer.One);
		AssertThat(Menu(0.1)).IsFalse();
		AssertThat(Menu(8.0, box: true)).IsFalse();
	}

	[TestCase]
	public void XIsForTheQuittingRowsOnly()
	{
		// The guest's order: Save 0, Save and Quit 1, Quit 2, Character Management 3.
		AssertThat(Fable3QuitToDesktop.SaveMenuWord(0, true)).IsNull();
		AssertThat(Fable3QuitToDesktop.SaveMenuWord(1, true)).IsEqual(Fable3QuitToDesktop.SaveAndQuitWord);
		AssertThat(Fable3QuitToDesktop.SaveMenuWord(2, true)).IsEqual(Fable3QuitToDesktop.QuitWord);
		AssertThat(Fable3QuitToDesktop.SaveMenuWord(3, true)).IsNull();
		// Save and Quit is ghosted while saving is not allowed; Quit is not.
		AssertThat(Fable3QuitToDesktop.SaveMenuWord(1, false)).IsNull();
		AssertThat(Fable3QuitToDesktop.SaveMenuWord(2, false)).IsEqual(Fable3QuitToDesktop.QuitWord);
		AssertThat(Fable3QuitToDesktop.SaveMenuWord(-1, true)).IsNull();
	}

	[TestCase]
	public void XSelectsTheRowAsTheGuestsOwnAcceptAndArmsTheLatch()
	{
		AssertThat(Fable3QuitToDesktop.TakeSaveMenuX(0, true, Fable3ActingPlayer.One)).IsNull();
		AssertThat(Fable3QuitToDesktop.Armed).IsFalse();
		AssertThat(Fable3QuitToDesktop.TakeSaveMenuX(1, false, Fable3ActingPlayer.One)).IsNull();
		AssertThat(Fable3QuitToDesktop.Armed).IsFalse();

		AssertThat(Fable3QuitToDesktop.TakeSaveMenuX(1, true, Fable3ActingPlayer.One)).IsEqual("savemenu-row:1:2:accept");
		AssertThat(Fable3QuitToDesktop.Armed).IsTrue();
		Fable3QuitToDesktop.Reset();
		AssertThat(Fable3QuitToDesktop.TakeSaveMenuX(2, false, Fable3ActingPlayer.Two)).IsEqual("savemenu-row:2:3:accept");
		AssertThat(Fable3QuitToDesktop.Armed).IsTrue();
	}

	[TestCase]
	public void TheArmedLatchEndsTheAppWhenTheSplashComesUpAndOnlyOnce()
	{
		AssertThat(Fable3QuitToDesktop.Step(1.0, splashUp: true)).IsFalse();

		Fable3QuitToDesktop.TakeSaveMenuX(2, true, Fable3ActingPlayer.One);
		// The guest's confirmation, save and teardown: no splash yet.
		AssertThat(Fable3QuitToDesktop.Step(30.0, splashUp: false)).IsFalse();
		AssertThat(Fable3QuitToDesktop.Armed).IsTrue();
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsTrue();
		AssertThat(Fable3QuitToDesktop.Armed).IsFalse();
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsFalse();
	}

	[TestCase]
	public void ARefusedConfirmationLetsTheLatchRunOut()
	{
		Fable3QuitToDesktop.TakeSaveMenuX(2, true, Fable3ActingPlayer.One);
		AssertThat(Fable3QuitToDesktop.Step(Fable3QuitToDesktop.WindowSeconds - 1.0, splashUp: false)).IsFalse();
		AssertThat(Fable3QuitToDesktop.Armed).IsTrue();
		AssertThat(Fable3QuitToDesktop.Step(2.0, splashUp: false)).IsFalse();
		AssertThat(Fable3QuitToDesktop.Armed).IsFalse();
		// A later return to the splash by the guest's own Quit is no quit to the desktop.
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsFalse();
	}

	/// <summary>B with the menu up is the box's No or the menu's Back: the guest's own Quit later is no exit.</summary>
	[TestCase]
	public void BWhileTheSaveMenuIsUpDropsTheLatch()
	{
		Fable3QuitToDesktop.TakeSaveMenuX(2, true, Fable3ActingPlayer.One);
		AssertThat(Fable3QuitToDesktop.WatchSaveMenu(0.016, Refii.Game.GameInput.PadA, boxHolds: true, leaving: false)).IsFalse();
		AssertThat(Fable3QuitToDesktop.Armed).IsTrue();
		AssertThat(Fable3QuitToDesktop.WatchSaveMenu(0.016, Refii.Game.GameInput.PadB, boxHolds: true, leaving: false)).IsTrue();
		AssertThat(Fable3QuitToDesktop.Armed).IsFalse();
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsFalse();
		// Nothing armed: nothing to drop.
		AssertThat(Fable3QuitToDesktop.WatchSaveMenu(0.016, Refii.Game.GameInput.PadB, boxHolds: false, leaving: false)).IsFalse();
	}

	/// <summary>B on the host's notice over the save menu (a refused save) answers the notice, not the menu, and X under it picks no row.</summary>
	[TestCase]
	public void APressOnTheHostsNoticeIsNoPressOnTheSaveMenu()
	{
		const uint b = Refii.Game.GameInput.PadB;
		AssertThat(Fable3StatedScreen.Heard(b, hostBoxUp: false)).IsEqual(b);
		Fable3QuitToDesktop.TakeSaveMenuX(2, true, Fable3ActingPlayer.One);
		AssertThat(Fable3QuitToDesktop.WatchSaveMenu(0.016, Fable3StatedScreen.Heard(b, hostBoxUp: true), boxHolds: false, leaving: false)).IsFalse();
		AssertThat(Fable3QuitToDesktop.Armed).IsTrue();
		string screen = FileText("Godot/src/Titles/Fable3/Fable3StatedScreen.cs");
		AssertThat(screen).Contains("PadDown(Fable3ActingPlayer.One)), Fable3Boxes.RefiiUp);");
		AssertThat(screen).Contains("PadDown(Fable3ActingPlayer.Two)), Fable3Boxes.RefiiUp);");
	}

	/// <summary>The menu standing with no box over it means the confirmation is gone and the game is not quitting.</summary>
	[TestCase]
	public void ASaveMenuLeftStandingWithNoBoxDropsTheLatch()
	{
		Fable3QuitToDesktop.TakeSaveMenuX(1, true, Fable3ActingPlayer.One);
		// The box takes a moment to come up, then holds for as long as the player reads it.
		AssertThat(Fable3QuitToDesktop.WatchSaveMenu(1.0, 0u, boxHolds: false, leaving: false)).IsFalse();
		AssertThat(Fable3QuitToDesktop.WatchSaveMenu(60.0, 0u, boxHolds: true, leaving: false)).IsFalse();
		AssertThat(Fable3QuitToDesktop.WatchSaveMenu(Fable3QuitToDesktop.IdleSeconds - 0.5, 0u, boxHolds: false, leaving: false)).IsFalse();
		AssertThat(Fable3QuitToDesktop.Armed).IsTrue();
		AssertThat(Fable3QuitToDesktop.WatchSaveMenu(1.0, 0u, boxHolds: false, leaving: false)).IsTrue();
		AssertThat(Fable3QuitToDesktop.Armed).IsFalse();

		// A new X starts the count again.
		Fable3QuitToDesktop.TakeSaveMenuX(2, true, Fable3ActingPlayer.One);
		AssertThat(Fable3QuitToDesktop.WatchSaveMenu(Fable3QuitToDesktop.IdleSeconds - 0.5, 0u, boxHolds: false, leaving: false)).IsFalse();
		AssertThat(Fable3QuitToDesktop.Armed).IsTrue();
	}

	[TestCase]
	public void ABoxAnsweredWithAnythingButYesThroughTheHostDropsTheLatch()
	{
		Fable3QuitToDesktop.TakeSaveMenuX(2, true, Fable3ActingPlayer.One);
		AssertThat(Fable3QuitToDesktop.BoxAnswered("box:1:40AB1AC0:yes")).IsFalse();
		AssertThat(Fable3QuitToDesktop.BoxAnswered("menubox:1:2")).IsFalse();
		AssertThat(Fable3QuitToDesktop.Armed).IsTrue();
		AssertThat(Fable3QuitToDesktop.BoxAnswered("box:1:40AB1AC0:no")).IsTrue();
		AssertThat(Fable3QuitToDesktop.Armed).IsFalse();
		AssertThat(Fable3QuitToDesktop.BoxAnswered("box:1:40AB1AC0:no")).IsFalse();
	}

	[TestCase]
	public void TheSplashTakesBPressedAndReleasedWhileItsPromptPulses()
	{
		Fable3QuitToDesktop.DriveSplash(0, 0u, true, Prompt);
		Fable3QuitToDesktop.DriveSplash(0, B, true, Prompt);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsFalse();
		Fable3QuitToDesktop.DriveSplash(0, 0u, true, Prompt);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsTrue();
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsFalse();

		// Any pad of the four; a pad that is none of them is ignored.
		Fable3QuitToDesktop.DriveSplash(3, B, true, Prompt);
		Fable3QuitToDesktop.DriveSplash(3, 0u, true, Prompt);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsTrue();
		Fable3QuitToDesktop.DriveSplash(4, B, true, Prompt);
		Fable3QuitToDesktop.DriveSplash(4, 0u, true, Prompt);
		Fable3QuitToDesktop.DriveSplash(-1, B, true, Prompt);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsFalse();
	}

	[TestCase]
	public void ABHeldFromBeforeThePromptOrReleasedAfterItAsksForNothing()
	{
		// Held from the box that was refused on the way out of a game, released on the splash.
		Fable3QuitToDesktop.DriveSplash(0, B, false, -1);
		Fable3QuitToDesktop.DriveSplash(0, B, true, 1);
		Fable3QuitToDesktop.DriveSplash(0, B, true, Prompt);
		Fable3QuitToDesktop.DriveSplash(0, 0u, true, Prompt);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsFalse();

		// Pressed on the prompt, START accepted meanwhile (state 3), released after.
		Fable3QuitToDesktop.DriveSplash(0, B, true, Prompt);
		Fable3QuitToDesktop.DriveSplash(0, B, true, 3);
		Fable3QuitToDesktop.DriveSplash(0, 0u, true, 3);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsFalse();

		// With no splash up B is the game's.
		Fable3QuitToDesktop.DriveSplash(0, B, false, Prompt);
		Fable3QuitToDesktop.DriveSplash(0, 0u, false, Prompt);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: false)).IsFalse();
	}

	[TestCase]
	public void TheSaveMenuShowsXOnItsQuittingRows()
	{
		static string Buttons(Fable3ScreenPage page) => string.Join(",", page.Prompts.Select(prompt => prompt.Button));

		var screen = new Fable3ScreenState { SaveRow = 1, SaveAllowed = true };
		Fable3ScreenPage page = Fable3ScreenModel.Compose("SaveMenu", new Dictionary<string, Probe>(), screen, Resolve)!.Value;
		AssertThat(Buttons(page)).IsEqual("A,B");

		screen.SaveRow = 2;
		page = Fable3ScreenModel.Compose("SaveMenu", new Dictionary<string, Probe>(), screen, Resolve)!.Value;
		AssertThat(Buttons(page)).IsEqual("A,B,X");
		AssertThat(page.Prompts[2].Label).IsEqual("Save and Quit to Desktop");

		screen.SaveRow = 3;
		page = Fable3ScreenModel.Compose("SaveMenu", new Dictionary<string, Probe>(), screen, Resolve)!.Value;
		AssertThat(Buttons(page)).IsEqual("A,B,X");
		AssertThat(page.Prompts[2].Label).IsEqual("Quit to Desktop");

		screen.SaveRow = 4;
		page = Fable3ScreenModel.Compose("SaveMenu", new Dictionary<string, Probe>(), screen, Resolve)!.Value;
		AssertThat(Buttons(page)).IsEqual("A,B");

		// No saving: the cursor starts on Quit, and Save and Quit has no X.
		screen = new Fable3ScreenState { SaveRow = 2, SaveAllowed = false };
		page = Fable3ScreenModel.Compose("SaveMenu", new Dictionary<string, Probe>(), screen, Resolve)!.Value;
		AssertThat(Buttons(page)).IsEqual("A,B");
		// The guest's own four rows are as they were: no row is invented.
		AssertThat(string.Join(",", page.Rows.Select(row => row.Name))).IsEqual("Save,SaveAndQuit,Quit,CharacterManagement");
	}

	/// <summary>Every prompt of the save menu says words with Fable 3 running, in every language: no key of ours or of the game's is drawn.</summary>
	[TestCase]
	public void TheSaveMenusPromptsShowNoRawKeyInFable3()
	{
		// The game's book has its own tags; anything else a prompt asks it for comes back as written.
		static string Book(string tag) => tag.StartsWith("GUI_", System.StringComparison.Ordinal) ? "words" : tag;
		static bool Raw(string label) => label.Length == 0 || label.Contains('_');

		var raw = new List<string>();
		string culture = Engine_GameCulture.Current;
		try
		{
			foreach (string code in Engine_OwnWords.Cultures)
			{
				Engine_GameCulture.Set(code);
				for (int row = 1; row <= 4; ++row)
				{
					var screen = new Fable3ScreenState { SaveRow = row, SaveAllowed = true };
					Fable3ScreenPage page = Fable3ScreenModel.Compose("SaveMenu", new Dictionary<string, Probe>(), screen, Book)!.Value;
					raw.AddRange(page.Prompts.Where(prompt => Raw(prompt.Label)).Select(prompt => $"{code} row {row} {prompt.Button} '{prompt.Label}'"));
				}
			}
		}
		finally
		{
			Engine_GameCulture.Set(culture);
		}

		AssertThat(string.Join("; ", raw)).IsEqual(string.Empty);
		foreach (string code in Engine_OwnWords.Cultures)
		{
			AssertThat(Engine_OwnWords.Fable3.Get(Fable3QuitToDesktop.SaveAndQuitWord, code)).IsNotNull();
			AssertThat(code == "en-uk" || Engine_OwnWords.Find(Fable3QuitToDesktop.SaveAndQuitWord, code) != "Save and Quit to Desktop").IsTrue();
		}
	}

	/// <summary>The menu stands for as long as the save takes: 32 s seen, on one core 6.5 s, against a count of 5 s.</summary>
	[TestCase]
	public void ASlowSaveAfterTheYesStillEndsTheApp()
	{
		AskedToSaveAndQuit();
		AssertThat(Fable3QuitToDesktop.BoxAnswered(Yes)).IsFalse();
		AssertThat(Menu(0.5, box: true)).IsFalse();
		// Before the guest says it is saving, and then the save.
		AssertThat(Menu(7.0)).IsFalse();
		AssertThat(Menu(140.0, leaving: true)).IsFalse();
		Fable3QuitToDesktop.SaveWritten(partner: false);
		// Between the save's screen and the quit's.
		AssertThat(Menu(7.0)).IsFalse();
		AssertThat(Menu(2.0, leaving: true)).IsFalse();
		AssertThat(Fable3QuitToDesktop.Armed).IsTrue();
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsTrue();
	}

	/// <summary>The guest's own word is enough: the yes may be given past Godot's boxes. A press meanwhile refuses nothing.</summary>
	[TestCase]
	public void TheGuestSayingItSavesStopsTheCountWithoutTheYesSeen()
	{
		AskedToSaveAndQuit();
		AssertThat(Menu(32.0, leaving: true, pressed: Refii.Game.GameInput.PadB)).IsFalse();
		Fable3QuitToDesktop.SaveWritten(partner: false);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsTrue();
	}

	/// <summary>No, by the pad or the pointer, still drops it at once, and a No to a question after the yes does too.</summary>
	[TestCase]
	public void ARefusalStillDropsTheQuit()
	{
		AskedToSaveAndQuit();
		AssertThat(Menu(0.01, box: true, pressed: Refii.Game.GameInput.PadB)).IsTrue();
		AssertThat(Fable3QuitToDesktop.Armed).IsFalse();

		// Even with the guest's loading screen up.
		AskedToSaveAndQuit();
		AssertThat(Menu(0.01, box: true, leaving: true, pressed: Refii.Game.GameInput.PadB)).IsTrue();

		AskedToSaveAndQuit();
		AssertThat(Fable3QuitToDesktop.BoxAnswered("box:1:40AB1AC0:no")).IsTrue();
		AssertThat(Fable3QuitToDesktop.Armed).IsFalse();

		// Refused past Godot's boxes: the menu is left standing.
		AskedToSaveAndQuit();
		AssertThat(Menu(Fable3QuitToDesktop.IdleSeconds + 0.5)).IsTrue();

		// The answered question was one ahead of the menu's own: the next is as open as the first.
		AskedToSaveAndQuit();
		Fable3QuitToDesktop.BoxAnswered(Yes);
		AssertThat(Menu(0.5, box: true)).IsFalse();
		AssertThat(Menu(0.5)).IsFalse();
		AssertThat(Menu(1.0, box: true)).IsFalse();
		AssertThat(Menu(0.01, box: true, pressed: Refii.Game.GameInput.PadB)).IsTrue();
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsFalse();
	}

	/// <summary>The guest quits to the splash whether or not its save was written; without one the app stays up.</summary>
	[TestCase]
	public void ASaveThatFailedDoesNotEndTheApp()
	{
		// A save from before the question is not this one's, nor is the couch partner's.
		Fable3QuitToDesktop.TakeSaveMenuX(1, true, Fable3ActingPlayer.One);
		Fable3QuitToDesktop.SaveWritten(partner: false);
		AssertThat(Menu(2.0, box: true)).IsFalse();
		Fable3QuitToDesktop.BoxAnswered(Yes);
		AssertThat(Menu(10.0, leaving: true)).IsFalse();
		Fable3QuitToDesktop.SaveWritten(partner: true);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsFalse();
		AssertThat(Fable3QuitToDesktop.Step(Fable3QuitToDesktop.SaveReportSeconds, splashUp: true)).IsFalse();
		AssertThat(Fable3QuitToDesktop.Armed).IsFalse();
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsFalse();

		// The save ended with none written and the game stayed on its menu: the menu's count runs again.
		AskedToSaveAndQuit();
		Fable3QuitToDesktop.BoxAnswered(Yes);
		AssertThat(Menu(10.0, leaving: true)).IsFalse();
		AssertThat(Menu(Fable3QuitToDesktop.IdleSeconds + 0.5)).IsTrue();

		// A report a moment behind the splash still counts.
		AskedToSaveAndQuit();
		Fable3QuitToDesktop.BoxAnswered(Yes);
		AssertThat(Fable3QuitToDesktop.Step(0.5, splashUp: true)).IsFalse();
		Fable3QuitToDesktop.SaveWritten(partner: false);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsTrue();

		// Quit saves nothing and waits for no save.
		Fable3QuitToDesktop.TakeSaveMenuX(2, true, Fable3ActingPlayer.One);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsTrue();
	}

	/// <summary>The three places that make it happen: the save menu's X, the pad drive, the splash's frame.</summary>
	[TestCase]
	public void ItIsWiredToTheSaveMenuThePadAndTheSplash()
	{
		string screen = FileText("Godot/src/Titles/Fable3/Fable3StatedScreen.cs");
		AssertThat(screen).Contains("Fable3QuitToDesktop.TakeSaveMenuX(menu.Selected, Fable3UiStatements.SaveMenuAllowed, player)");

		// X is not taken while a box is over the menu, and a refusal is watched for every frame the menu is up.
		AssertThat(screen).Contains("Fable3QuitToDesktop.WatchSaveMenu(delta, pressedOne | pressedTwo, boxHolds, leaving)");
		AssertThat(screen).Contains("if (!boxHolds && (pressed & Refii.Game.GameInput.ButtonX) != 0 &&");
		AssertThat(FileText("Godot/src/Titles/Fable3/Fable3Boxes.cs")).Contains("Fable3QuitToDesktop.BoxAnswered(action)");

		// The guest's own words that it saves, leaves and has written its save.
		AssertThat(screen).Contains("GetLoadingScreen() is { Screen: not 0u } || !Refii.Host.HostBridge.IsInGame;");
		AssertThat(FileText("Godot/src/Engine/mods/Engine_RefiiHost.cs")).Contains("Engine_TitleGame.Active.OnSaveWritten(PartnerSaveWritten(fields));");
		AssertThat(Refii.Mods.RefiiHost.PartnerSaveWritten("player=2,name='Hero001',partner=1")).IsTrue();
		AssertThat(Refii.Mods.RefiiHost.PartnerSaveWritten("player=1,name='Hero000'")).IsFalse();
		Fable3QuitToDesktop.TakeSaveMenuX(1, true, Fable3ActingPlayer.One);
		Fable3QuitToDesktop.BoxAnswered(Yes);
		Refii.Core.Engine_TitleGame.For(Engine_Title.Fable3).OnSaveWritten(partner: false);
		AssertThat(Fable3QuitToDesktop.Step(0.016, splashUp: true)).IsTrue();

		string input = FileText("Godot/src/Titles/Fable3/Fable3Input.cs");
		AssertThat(input).Contains("Fable3QuitToDesktop.DriveSplash(pad, published.Packet.Buttons, Fable3Splash.Showing, Fable3Splash.StatedState);");

		string splash = FileText("Godot/src/Titles/Fable3/Fable3Splash.cs");
		int step = splash.IndexOf("Fable3QuitToDesktop.Step(delta, Showing && StatedState >= Fable3QuitToDesktop.SplashPrompt)", System.StringComparison.Ordinal);
		int exit = splash.IndexOf("Refii.Game.GameExit.ToDesktop(GetTree());", System.StringComparison.Ordinal);
		AssertThat(step).IsGreaterEqual(0);
		AssertThat(exit).IsGreater(step);
	}
}
