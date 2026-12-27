namespace Refii.Titles.Fable2;

/// <summary>
/// FABLE 2'S QUIT TO THE DESKTOP: a quitting pause row (<c>PauseQuit:&lt;1|2&gt;</c>) arms a latch and posts
/// the guest's own title row; the guest runs its confirmation, save and teardown, and the front end coming
/// up is it reporting all three done, the only point at which ending the process cannot cut a save short.
/// </summary>
/// <remarks>
/// <para>A SAVE THAT FAILED ENDS NOTHING, as in Fable 3 (Fable3QuitToDesktop). The guest goes to its title
/// whether or not its save was written (box 24's yes: <c>sub_82445398</c>, then <c>sub_82312530</c>), so Save
/// and Quit ends the app only when a written save was reported since the row and none was refused. The saves
/// of a couch game are both heroes': one refused is enough to stay. The row is ghosted while no save can be
/// made, so a save always follows its yes.</para>
/// <para>Pure but for the latch's own state, so the tests run it.</para>
/// </remarks>
public static class Fable2QuitToDesktop
{
	/// <summary>
	/// How long an armed quit waits for the front end. A bound on the latch, not a claim about the guest: a
	/// player can refuse the box, leave the pause list and play on, and the latch would then fire on some
	/// later return to the title.
	/// </summary>
	public const double WindowSeconds = 120.0;

	/// <summary>How long the front end waits for the report of Save and Quit's save, a frame or two behind at most.</summary>
	public const double SaveReportSeconds = 2.0;

	/// <summary>The rows' number for Save and Quit (0 save and continue, 2 quit without saving).</summary>
	public const string SaveAndQuitRow = "1";

	private static double _window;
	private static double _unreported;
	private static bool _saves;
	private static bool _written;
	private static bool _refused;

	/// <summary>A quit to the desktop is waiting for the front end.</summary>
	public static bool Armed => _window > 0.0;

	/// <summary>A quitting row was taken; <paramref name="row"/> is its saving answer.</summary>
	public static void Arm(string row)
	{
		Disarm();
		_window = WindowSeconds;
		_saves = row == SaveAndQuitRow;
	}

	/// <summary>The guest wrote a save package; only a written one is reported here.</summary>
	public static void SaveWritten()
	{
		if (Armed)
		{
			_written = true;
			_window = WindowSeconds;
		}
	}

	/// <summary>The disk refused a save (Engine_SaveRefused tells the player).</summary>
	public static void SaveRefused() => _refused |= Armed;

	/// <summary>
	/// One frame of <paramref name="delta"/> seconds. True once, when the app should end now: the front end is
	/// up and, for Save and Quit, its save is written. A refused save drops the latch there, and so does one
	/// nobody reported within <see cref="SaveReportSeconds"/>.
	/// </summary>
	public static bool Step(double delta, bool frontEndUp)
	{
		if (!Armed)
		{
			return false;
		}

		if (!frontEndUp)
		{
			_window -= delta;
			return false;
		}

		if (_saves && (_refused || !_written))
		{
			_unreported += delta;
			if (_refused || _unreported >= SaveReportSeconds)
			{
				Disarm();
			}

			return false;
		}

		Disarm();
		return true;
	}

	/// <summary>Drops an armed quit: the player refused the box, or a new session.</summary>
	public static void Disarm()
	{
		_window = _unreported = 0.0;
		_saves = _written = _refused = false;
	}
}
