namespace Refii.Tests.Titles;

using GdUnit4;
using static GdUnit4.Assertions;
using Refii.Text;
using Refii.Titles.Fable3;

/// <summary>The splash's START as a Godot lever (Fable3SplashInput, splash_screen.cpp).</summary>
[TestSuite]
public class Fable3SplashInputTests
{
	[TestCase]
	public void TheSplashTakesStartOnItsReleaseForThePadThatReleasedIt()
	{
		const uint start = Fable3SplashInput.Start;
		AssertThat(Fable3SplashInput.Lever(0, start, 0u, splashUp: true)).IsEqual("splash-start:0");
		AssertThat(Fable3SplashInput.Lever(2, start | 0x1000u, 0x1000u, splashUp: true)).IsEqual("splash-start:2");
		// The press, a held START and a release with no splash up post nothing.
		AssertThat(Fable3SplashInput.Lever(0, 0u, start, splashUp: true)).IsNull();
		AssertThat(Fable3SplashInput.Lever(0, start, start, splashUp: true)).IsNull();
		AssertThat(Fable3SplashInput.Lever(0, start, 0u, splashUp: false)).IsNull();
	}

	/// <summary>The splash reads its fonts and lines again when the game states another language, and only then.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void TheSplashFollowsALanguageStatedAfterItsFirstShowing()
	{
		Engine_GameCulture.ResetForTests();
		var splash = new Fable3Splash();
		try
		{
			Engine_GameCulture.Set("en-uk");
			AssertThat(splash.ReadWords()).IsTrue();
			AssertThat(splash.ReadWords()).IsFalse();
			Engine_GameCulture.Set("ru-ru");
			AssertThat(splash.ReadWords()).IsTrue();
			AssertThat(splash.WordsIn).IsEqual("ru-ru");
			AssertThat(splash.ReadWords()).IsFalse();
		}
		finally
		{
			splash.Free();
			Engine_GameCulture.ResetForTests();
		}
	}
}
