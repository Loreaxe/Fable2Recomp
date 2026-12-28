namespace Refii.Tests;

using GdUnit4;
using Refii.Game;
using static GdUnit4.Assertions;

/// <summary>A film watched without touching anything is not a menu left alone (<see cref="GameIdlePower"/>).</summary>
[TestSuite]
public class IdlePowerFilmTests
{
	private const double Frame = 1.0 / 60.0;

	/// <summary>Seconds of a held world, nobody touching anything; whether the last frame was capped.</summary>
	private static bool CappedAfter(double seconds, bool filmUp, ref double idle)
	{
		bool capped = false;
		for (double t = 0; t < seconds; t += Frame)
		{
			idle = GameIdlePower.IdleAfter(idle, Frame, loading: false, filmUp);
			capped |= GameIdlePower.ShouldCapIdleMenu(idle, menuUp: true, panelUp: false, coop: false, loadCoverHeld: false);
		}

		return capped;
	}

	[TestCase]
	public void TheOpeningFilmIsNeverCapped()
	{
		double idle = 0;
		AssertThat(CappedAfter(76.4, filmUp: true, ref idle)).IsFalse();
	}

	[TestCase]
	public void WhatFollowsAFilmStartsFresh()
	{
		double idle = 0;
		CappedAfter(76.4, filmUp: true, ref idle);
		AssertThat(CappedAfter(5, filmUp: false, ref idle)).IsFalse();
	}

	[TestCase]
	public void AnUntouchedMenuIsStillCapped()
	{
		double idle = 0;
		AssertThat(CappedAfter(GameIdlePower.MenuIdleSeconds - 1, filmUp: false, ref idle)).IsFalse();
		AssertThat(CappedAfter(2, filmUp: false, ref idle)).IsTrue();
	}

	/// <summary>A box that opens after minutes of an untouched scene counts from its own opening.</summary>
	[TestCase]
	public void ABoxAfterALongSceneIsNotOldAlready()
	{
		const double scene = 300;
		AssertThat(GameIdlePower.MenuSeconds(scene, 0.1)).IsEqual(0.1);
		AssertThat(GameIdlePower.MenuSeconds(scene + 31, 31)).IsEqual(31.0);
		AssertThat(GameIdlePower.MenuSeconds(2, 31)).IsEqual(2.0);
	}

	[TestCase]
	public void FilmsCreditsAndTableGamesAreWatched()
	{
		AssertThat(GameIdlePower.ScreenIsWatched(filmPlays: true, runsItself: false, isPlayed: false)).IsTrue();
		AssertThat(GameIdlePower.ScreenIsWatched(filmPlays: false, runsItself: true, isPlayed: false)).IsTrue();
		AssertThat(GameIdlePower.ScreenIsWatched(filmPlays: false, runsItself: false, isPlayed: true)).IsTrue();
		AssertThat(GameIdlePower.ScreenIsWatched(filmPlays: false, runsItself: false, isPlayed: false)).IsFalse();
	}

	/// <summary>A stick at full tilt sends no more events; one at rest reads a little off zero.</summary>
	[TestCase]
	public void AHeldStickIsAHandAndRestNoiseIsNot()
	{
		AssertThat(GameIdlePower.AxisHeld(1f)).IsTrue();
		AssertThat(GameIdlePower.AxisHeld(-0.6f)).IsTrue();
		AssertThat(GameIdlePower.AxisHeld(0.08f)).IsFalse();
	}
}
