namespace Refii.Tests.Titles;

using System.IO;
using System.Runtime.CompilerServices;
using GdUnit4;
using static GdUnit4.Assertions;
using Refii.Core;
using Refii.Titles.Fable2;

/// <summary>
/// Fable 2's quit to the desktop (Fable2QuitToDesktop): the latch the quitting pause rows arm, which ends
/// the app when the front end comes up, for Save and Quit only with its save written.
/// </summary>
[TestSuite]
public class Fable2QuitToDesktopTests
{
	private const string SaveAndQuit = "1";
	private const string QuitWithoutSaving = "2";
	private const double Frame = 0.016;

	private static string FileText(string repoPath, [CallerFilePath] string source = "") =>
		File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "../../../..", repoPath))).Replace("\r\n", "\n");

	private static Engine_TitleGame Title => Engine_TitleGame.For(Engine_Title.Fable2);

	[BeforeTest]
	public void NothingArmed() => Fable2QuitToDesktop.Disarm();

	[AfterTest]
	public void NothingLeftArmed() => Fable2QuitToDesktop.Disarm();

	[TestCase]
	public void ARefusedSaveLeavesTheAppUp()
	{
		Fable2QuitToDesktop.Arm(SaveAndQuit);
		Title.OnSaveRefused();
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: false)).IsFalse();
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsFalse();
		AssertThat(Fable2QuitToDesktop.Armed).IsFalse();
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsFalse();

		// One of the couch's two heroes refused, in either order.
		Fable2QuitToDesktop.Arm(SaveAndQuit);
		Title.OnSaveWritten(partner: false);
		Title.OnSaveRefused();
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsFalse();
		Fable2QuitToDesktop.Arm(SaveAndQuit);
		Title.OnSaveRefused();
		Title.OnSaveWritten(partner: false);
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsFalse();
	}

	[TestCase]
	public void ASaveNobodyReportedLeavesTheAppUp()
	{
		// A save from before the row is not this one's.
		Title.OnSaveWritten(partner: false);
		Fable2QuitToDesktop.Arm(SaveAndQuit);
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsFalse();
		AssertThat(Fable2QuitToDesktop.Armed).IsTrue();
		AssertThat(Fable2QuitToDesktop.Step(Fable2QuitToDesktop.SaveReportSeconds, frontEndUp: true)).IsFalse();
		AssertThat(Fable2QuitToDesktop.Armed).IsFalse();
	}

	[TestCase]
	public void ASlowSaveThatSucceedsStillQuits()
	{
		Fable2QuitToDesktop.Arm(SaveAndQuit);
		AssertThat(Fable2QuitToDesktop.Step(100.0, frontEndUp: false)).IsFalse();
		Title.OnSaveWritten(partner: false);
		AssertThat(Fable2QuitToDesktop.Step(100.0, frontEndUp: false)).IsFalse();
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsTrue();
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsFalse();

		// The report a moment behind the front end.
		Fable2QuitToDesktop.Arm(SaveAndQuit);
		AssertThat(Fable2QuitToDesktop.Step(0.5, frontEndUp: true)).IsFalse();
		Title.OnSaveWritten(partner: false);
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsTrue();
	}

	[TestCase]
	public void QuitWithoutSavingQuitsAtOnce()
	{
		Fable2QuitToDesktop.Arm(QuitWithoutSaving);
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsTrue();

		// An autosave refused earlier is no reason to stay.
		Fable2QuitToDesktop.Arm(QuitWithoutSaving);
		Title.OnSaveRefused();
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsTrue();
	}

	[TestCase]
	public void AnUnusedLatchRunsOutAndARefusalOfTheLastQuitIsForgotten()
	{
		Fable2QuitToDesktop.Arm(QuitWithoutSaving);
		AssertThat(Fable2QuitToDesktop.Step(Fable2QuitToDesktop.WindowSeconds, frontEndUp: false)).IsFalse();
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsFalse();

		Fable2QuitToDesktop.Arm(SaveAndQuit);
		Title.OnSaveRefused();
		Fable2QuitToDesktop.Arm(SaveAndQuit);
		Title.OnSaveWritten(partner: false);
		AssertThat(Fable2QuitToDesktop.Step(Frame, frontEndUp: true)).IsTrue();
	}

	/// <summary>The pause row arms it, another row drops it, the frame asks it before the app ends, and the host tells it.</summary>
	[TestCase]
	public void ItIsWired()
	{
		AssertThat(FileText("Godot/src/Titles/Fable2/game/GameUiCommands.cs")).Contains("Fable2QuitToDesktop.Arm(saving);");
		string ui = FileText("Godot/src/Titles/Fable2/game/GameUi.cs");
		AssertThat(ui).Contains("Fable2QuitToDesktop.Disarm();");
		AssertThat(ui).Contains("if (Fable2QuitToDesktop.Step(delta, frontEndUp))\n\t\t\t{\n\t\t\t\tGameExit.ToDesktop(GetTree());");
		int first = ui.IndexOf("GameExit.ToDesktop(", System.StringComparison.Ordinal);
		AssertThat(ui.IndexOf("GameExit.ToDesktop(", first + 1, System.StringComparison.Ordinal)).IsEqual(-1);
		AssertThat(FileText("Godot/src/Engine/mods/Engine_RefiiHost.cs"))
			.Contains("Engine_SaveRefused.Tell(kind == Refii.Save.Engine_SaveRefused.NewHeroKind);\n\t\t\t\tRefii.Core.Engine_TitleGame.Active.OnSaveRefused();");
	}
}
