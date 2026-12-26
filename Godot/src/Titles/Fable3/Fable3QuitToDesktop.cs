namespace Refii.Titles.Fable3;

using Refii.Text;
using Refii.Ui;

/// <summary>
/// FABLE 3'S QUIT TO DESKTOP, the host's as it is in Fable 2: the 360 game has no such thing (its Quit
/// leaves the world for the "Press START" splash and the console owned everything past that), so nothing
/// in the guest ends the app.
/// </summary>
/// <remarks>
/// <para>FROM A GAME: X on the save menu's Save and Quit or Quit row. It selects that row as A would
/// (<see cref="Fable3BoxAnswers.SaveMenuRow"/>: the guest's own confirmation, its save, its teardown) and
/// arms a latch; the app ends when the splash comes up, which is the guest reporting all three done and the
/// only point at which ending the process cannot cut a save in flight. Fable 2's pause rows work the same
/// way (GameUi's quit latch). No row is invented in the guest's list and its cursor is untouched, as with
/// X over the Game Settings pages (<see cref="Fable3HostOptions"/>); the page shows the prompt.</para>
/// <para>A REFUSAL DROPS THE LATCH, or it would outlive the "no" and turn a later quit to the splash into
/// an exit (Fable 2 drops its latch on the next choice for the same reason): B while the menu is up (the
/// box's No, or the menu's Back), a box answered with anything but yes by the pointer, and a menu that
/// stands <see cref="IdleSeconds"/> with no box over it and the question unanswered. Past those, the latch
/// runs out after <see cref="WindowSeconds"/>.</para>
/// <para>AFTER THE YES THE MENU STILL STANDS on Save and Quit: the guest saves, then leaves, and only the
/// screen manager's destruction ends the menu (save_menu_confirm.cpp). That takes as long as the machine
/// takes, so neither count runs from the yes on, nor while the guest says it is saving or leaving.</para>
/// <para>A SAVE THAT FAILED ENDS NOTHING. The guest quits to the splash whether or not its save was written,
/// so Save and Quit ends the app only when a written save was reported since the question
/// (<see cref="SaveWritten"/>); else the app stays on the splash.</para>
/// <para>FROM THE SPLASH: B, pressed and released while the prompt pulses. Nothing is unsaved there, so
/// there is no confirmation, as on Fable 2's front end row. The splash's handler acts on START alone
/// (splash_screen.cpp), so B is free.</para>
/// <para>Pure but for the latch's own state, so the tests run it.</para>
/// </remarks>
public static class Fable3QuitToDesktop
{
	/// <summary>How long an armed latch waits for the splash: Fable 2's bound.</summary>
	public const double WindowSeconds = 120.0;

	/// <summary>The splash's state while its prompt pulses and START is taken (<see cref="Fable3Splash"/>).</summary>
	public const int SplashPrompt = 2;

	/// <summary>Our words for the three captions (<see cref="Engine_OwnWords"/>), as Fable 2's rows say them.</summary>
	public const string QuitWord = "REFII_QUIT_TO_DESKTOP";
	public const string SaveAndQuitWord = "REFII_F3_SAVE_QUIT_DESKTOP";

	/// <summary>How long the save menu may stand with no box over it before an armed latch is dropped.</summary>
	public const double IdleSeconds = 5.0;

	/// <summary>How long the splash waits for the report of the save that Save and Quit made, a frame or two behind at most.</summary>
	public const double SaveReportSeconds = 2.0;

	private static double _window;
	private static double _menuIdle;

	/// <summary>The latch is Save and Quit's: the splash must find its save written.</summary>
	private static bool _saves;

	/// <summary>A question stood over the menu since X, it was answered yes, and its box has gone since.</summary>
	private static bool _asked;
	private static bool _answered;
	private static bool _answeredBoxGone;

	/// <summary>The guest said it is saving or leaving.</summary>
	private static bool _leaving;
	private static bool _saveWritten;
	private static double _unreported;
	private static bool _requested;
	private static readonly bool[] Began = new bool[4];
	private static readonly uint[] Was = new uint[4];

	/// <summary>Whether the app ends when the splash next comes up.</summary>
	public static bool Armed => _window > 0.0;

	/// <summary>
	/// The word for X over the save menu's 0-based <paramref name="row"/>, or null where X does nothing:
	/// Save and Quit (1) while saving is allowed, Quit (2).
	/// </summary>
	public static string? SaveMenuWord(int row, bool saveAllowed) => row switch
	{
		1 when saveAllowed => SaveAndQuitWord,
		2 => QuitWord,
		_ => null,
	};

	/// <summary>The caption for <paramref name="word"/>: a title's own wording where there is no desktop (<see cref="Engine_UiHostLabels"/>).</summary>
	public static string Caption(string word) => Engine_OwnWords.Say(Engine_UiHostLabels.Resolve(word));

	/// <summary>
	/// X on the save menu's 0-based <paramref name="row"/> by local <paramref name="player"/>: the lever that
	/// selects the row, with the latch armed; null, and nothing armed, on a row X does nothing for.
	/// </summary>
	public static string? TakeSaveMenuX(int row, bool saveAllowed, int player)
	{
		if (SaveMenuWord(row, saveAllowed) is null || Fable3BoxAnswers.SaveMenuRow(row, true, player) is not { } lever)
		{
			return null;
		}

		Disarm();
		_window = WindowSeconds;
		_saves = row == 1;
		return lever;
	}

	/// <summary>
	/// One frame of <paramref name="delta"/> seconds with the save menu up: <paramref name="pressed"/> is
	/// what the local players pressed this frame, <paramref name="boxHolds"/> whether a box is over the
	/// menu, <paramref name="leaving"/> whether the guest says it is saving or out of the game. True when an
	/// armed latch was dropped here: the player refused or backed out.
	/// </summary>
	public static bool WatchSaveMenu(double delta, uint pressed, bool boxHolds, bool leaving)
	{
		if (_window <= 0.0)
		{
			return false;
		}

		if (_answered && !boxHolds)
		{
			_answeredBoxGone = true;
		}
		else if (_answeredBoxGone && boxHolds)
		{
			// Another box after the answered one: open until it is answered itself.
			_answered = _answeredBoxGone = false;
		}

		if (_leaving && !leaving && !_saveWritten)
		{
			// It stopped with no save written and the menu is still up: it did not quit, so the count runs again.
			_answered = _answeredBoxGone = false;
		}

		_leaving = leaving;
		_asked |= boxHolds;
		if (leaving)
		{
			_window = WindowSeconds;
		}

		_menuIdle = boxHolds || leaving || _answered || _saveWritten ? 0.0 : _menuIdle + delta;

		// B refuses the question, or backs out of the menu. Past the yes, with the box not yet gone or the
		// guest saving, it refuses nothing.
		bool refusable = boxHolds ? !_answered : !leaving;
		if (((pressed & Refii.Game.GameInput.PadB) == 0u || !refusable) && _menuIdle < IdleSeconds)
		{
			return false;
		}

		Disarm();
		return true;
	}

	/// <summary>
	/// A box answered through the host with <paramref name="action"/> (`box:&lt;p&gt;:&lt;HEX&gt;:&lt;answer&gt;`):
	/// yes stops the counts, anything else drops an armed latch. True when it dropped one.
	/// </summary>
	public static bool BoxAnswered(string action)
	{
		if (_window <= 0.0 || !action.StartsWith("box:", System.StringComparison.Ordinal))
		{
			return false;
		}

		if (action.EndsWith(":yes", System.StringComparison.Ordinal))
		{
			_window = WindowSeconds;
			_asked = _answered = true;
			_answeredBoxGone = false;
			return false;
		}

		Disarm();
		return true;
	}

	/// <summary>
	/// The guest wrote a save package (only a successful write is reported). It counts as Save and Quit's once
	/// the question has been up; the couch partner's (<paramref name="partner"/>) is not the game's own save.
	/// </summary>
	public static void SaveWritten(bool partner) => _saveWritten |= _window > 0.0 && _asked && !partner;

	/// <summary>
	/// One published state of guest pad <paramref name="pad"/> (0-based): B that went down while the splash's
	/// prompt pulsed and comes up while it still does asks for the quit. A B held from before the splash (the
	/// press that refused a box on the way out of a game) asks for nothing.
	/// </summary>
	public static void DriveSplash(int pad, uint buttons, bool splashUp, int splashState)
	{
		if (pad < 0 || pad >= Was.Length)
		{
			return;
		}

		bool prompt = splashUp && splashState == SplashPrompt;
		bool was = (Was[pad] & Refii.Game.GameInput.PadB) != 0u;
		bool now = (buttons & Refii.Game.GameInput.PadB) != 0u;
		if (!prompt)
		{
			Began[pad] = false;
		}
		else if (!was && now)
		{
			Began[pad] = true;
		}
		else if (was && !now && Began[pad])
		{
			Began[pad] = false;
			_requested = true;
		}

		Was[pad] = buttons;
	}

	/// <summary>
	/// One frame of <paramref name="delta"/> seconds. True once, when the app should end now: the splash's B,
	/// or the armed latch finding the splash up, for Save and Quit with its save written; without one the
	/// latch is dropped after <see cref="SaveReportSeconds"/>. It runs out after <see cref="WindowSeconds"/>.
	/// </summary>
	public static bool Step(double delta, bool splashUp)
	{
		if (_requested)
		{
			Reset();
			return true;
		}

		if (_window <= 0.0)
		{
			return false;
		}

		if (splashUp && _saves && !_saveWritten)
		{
			_unreported += delta;
			if (_unreported >= SaveReportSeconds)
			{
				Disarm();
			}

			return false;
		}

		if (splashUp)
		{
			Reset();
			return true;
		}

		_window -= delta;
		return false;
	}

	private static void Disarm()
	{
		_window = _menuIdle = _unreported = 0.0;
		_saves = _asked = _answered = _answeredBoxGone = _leaving = _saveWritten = false;
	}

	/// <summary>Nothing armed, asked or held: a new session, and the tests.</summary>
	public static void Reset()
	{
		Disarm();
		_requested = false;
		System.Array.Clear(Began);
		System.Array.Clear(Was);
	}
}
