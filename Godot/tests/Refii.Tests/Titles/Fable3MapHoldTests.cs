namespace Refii.Tests.Titles;

using GdUnit4;
using Refii.Titles.Fable3;
using static GdUnit4.Assertions;

/// <summary>
/// The game's picture in the black's place while the M key opens the world map (Fable3MapHold). Pure.
/// </summary>
[TestSuite]
public class Fable3MapHoldTests
{
	private const double Frame = 1.0 / 60.0;

	/// <summary>The measured open: the fade out, the guest's block, the table, the fade in.</summary>
	[TestCase]
	public void ThePictureTakesTheBlacksPlaceUntilTheMapFadesIn()
	{
		var hold = new Fable3MapHold();
		AssertThat(hold.Ask(0.0)).IsTrue();
		hold.Opened();
		AssertThat(hold.Step(0.016, 0f, true, false, false)).IsEqual(0f);
		AssertThat(hold.Step(0.05, 0.51f, true, false, false)).IsEqual(0.51f);
		AssertThat(hold.Step(0.1, 0.79f, true, false, false)).IsEqual(0.79f);
		AssertThat(hold.Step(0.15, 1f, true, false, false)).IsEqual(1f);
		// The guest makes the Sanctuary's screen: one long frame.
		AssertThat(hold.Step(0.65, 1f, true, false, false)).IsEqual(1f);
		AssertThat(hold.Step(0.9, 1f, true, true, false)).IsEqual(1f);
		AssertThat(hold.Step(1.36, 1f, true, true, true)).IsEqual(1f);

		// The fade in: the picture goes no later than a quarter of a second after the guest's black.
		double now = 1.36;
		float fade = 1f, last = 1f;
		while (hold.Active && now < 3.0)
		{
			now += Frame;
			fade = System.Math.Max(0f, fade - (float)(Frame / 0.25));
			float alpha = hold.Step(now, fade, true, true, true);
			AssertThat(alpha).IsLessEqual(last);
			AssertThat(alpha).IsGreaterEqual(fade);
			last = alpha;
		}
		AssertThat(hold.Active).IsFalse();
		AssertThat(now).IsLess(1.7);
	}

	/// <summary>A refused key never reaches the toggle: whatever fades then is drawn as the guest has it.</summary>
	[TestCase]
	public void ARefusedKeyHoldsNothing()
	{
		var hold = new Fable3MapHold();
		hold.Ask(0.0);
		AssertThat(hold.Step(0.1, 0.5f, true, false, false)).IsEqual(0f);
		AssertThat(hold.Step(0.2, 1f, true, false, false)).IsEqual(0f);
		AssertThat(hold.Step(Fable3MapHold.AskLimit + 0.1, 0f, true, false, false)).IsEqual(0f);
		AssertThat(hold.Active).IsFalse();

		// The Sanctuary's own table calls the toggle with no key of ours.
		hold.Opened();
		AssertThat(hold.Step(3.0, 1f, true, false, false)).IsEqual(0f);
		AssertThat(hold.Active).IsFalse();
	}

	[TestCase]
	public void WithoutAPictureTheBlackStands()
	{
		var hold = new Fable3MapHold();
		hold.Ask(0.0);
		hold.Opened();
		AssertThat(hold.Step(0.1, 1f, false, false, false)).IsEqual(0f);
	}

	/// <summary>A table still waiting for its models keeps the picture, but not for ever.</summary>
	[TestCase]
	public void ATableWaitingForItsModelsKeepsThePicture()
	{
		var hold = new Fable3MapHold();
		hold.Ask(0.0);
		hold.Opened();
		hold.Step(0.1, 1f, true, false, false);
		hold.Step(1.0, 1f, true, true, false);
		AssertThat(hold.Step(1.5, 0f, true, true, false)).IsEqual(1f);
		AssertThat(hold.Step(1.5 + Frame, 0f, true, true, true)).IsBetween(0.9f, 0.95f);

		hold.Drop();
		hold.Ask(10.0);
		hold.Opened();
		hold.Step(10.1, 1f, true, false, false);
		hold.Step(11.0, 1f, true, true, false);
		AssertThat(hold.Step(11.0 + Fable3MapHold.WaitLimit, 0f, true, true, false)).IsEqual(1f);
		AssertThat(hold.Step(11.1 + Fable3MapHold.WaitLimit, 0f, true, true, false)).IsLess(1f);
	}

	/// <summary>No map comes: the fade's end takes the picture away, and a fade that never ends loses it.</summary>
	[TestCase]
	public void APictureNeverOutstaysItsLimits()
	{
		var hold = new Fable3MapHold();
		hold.Ask(0.0);
		hold.Opened();
		hold.Step(0.1, 1f, true, false, false);
		double now = 0.5;
		for (; hold.Active && now < 2.0; now += Frame)
		{
			hold.Step(now, 0f, true, false, false);
		}
		AssertThat(now).IsLess(0.85);

		hold.Ask(5.0);
		hold.Opened();
		AssertThat(hold.Step(5.1, 1f, true, false, false)).IsEqual(1f);
		AssertThat(hold.Step(5.2 + Fable3MapHold.HoldLimit, 1f, true, true, true)).IsEqual(0f);
		AssertThat(hold.Active).IsFalse();
	}

	[TestCase]
	public void ASecondPressLeavesTheHoldAlone()
	{
		var hold = new Fable3MapHold();
		AssertThat(hold.Ask(0.0)).IsTrue();
		AssertThat(hold.Ask(0.1)).IsTrue();
		hold.Opened();
		AssertThat(hold.Ask(0.2)).IsFalse();
		AssertThat(hold.Step(0.3, 1f, true, false, false)).IsEqual(1f);
		AssertThat(hold.Ask(0.4)).IsFalse();
	}
}
