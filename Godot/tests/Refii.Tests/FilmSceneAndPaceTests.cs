namespace Refii.Tests;

using GdUnit4;
using Refii.Video;
using static GdUnit4.Assertions;

/// <summary>The scene behind a full-screen film, and the one-line account of how evenly a film ran.</summary>
[TestSuite]
public class FilmSceneAndPaceTests
{
	private const double Thirtieth = 1.0 / 30.0;

	[TestCase]
	public void AFullScreenFilmHidesTheLoadedScene()
	{
		AssertThat(Engine_FilmScene.Hidden(true, true, 2291, Thirtieth, loadHeld: false)).IsTrue();
	}

	[TestCase]
	public void TheSceneDrawsWhileNothingCoversIt()
	{
		// No picture yet, and a film inside a menu's card.
		AssertThat(Engine_FilmScene.Hidden(false, true, 2291, Thirtieth, loadHeld: false)).IsFalse();
		AssertThat(Engine_FilmScene.Hidden(true, false, 2291, Thirtieth, loadHeld: false)).IsFalse();
	}

	[TestCase]
	public void ALevelThatStillBuildsKeepsDrawing()
	{
		AssertThat(Engine_FilmScene.Hidden(true, true, 2291, Thirtieth, loadHeld: true)).IsFalse();
	}

	[TestCase]
	public void TheSceneIsBackBeforeTheFilmEnds()
	{
		AssertThat(Engine_FilmScene.Hidden(true, true, 61, Thirtieth, loadHeld: false)).IsTrue();
		AssertThat(Engine_FilmScene.Hidden(true, true, 59, Thirtieth, loadHeld: false)).IsFalse();
		AssertThat(Engine_FilmScene.Hidden(true, true, 0, Thirtieth, loadHeld: false)).IsFalse();
	}

	[TestCase]
	public void ThePaceCountsPassedOverPicturesAndLongWaits()
	{
		var pace = default(Engine_FilmPace);
		pace.Note(1, 5.0); // the wait for the first picture is the open, not a stutter
		pace.Note(0, 0.02);
		pace.Note(1, 0.02);
		pace.Note(3, 0.1);
		pace.Note(4, 0.25);
		AssertThat(pace.Shown).IsEqual(4);
		AssertThat(pace.PassedOver).IsEqual(5);
		AssertThat(pace.SeenWaits).IsEqual(2);
		AssertThat(pace.StillWaits).IsEqual(1);
		AssertThat(pace.LongestSeconds).IsEqualApprox(0.25, 1e-9);
	}
}
