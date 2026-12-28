namespace Refii.Video;

/// <summary>
/// How evenly a film ran: the film frames that reached the screen, those decoded and passed over to
/// catch up, and the waits between two pictures. One line of it in the log says whether a report of
/// a stuttering film is a slow decode or a frame that something else held up.
/// </summary>
public struct Engine_FilmPace
{
	/// <summary>A wait between two pictures from here on is one the eye sees at 25 to 30 pictures a second.</summary>
	public const double SeenSeconds = 0.075;

	/// <summary>A wait from here on reads as the film standing still.</summary>
	public const double StillSeconds = 0.2;

	public int Shown { get; private set; }

	public int PassedOver { get; private set; }

	public int SeenWaits { get; private set; }

	public int StillWaits { get; private set; }

	public double LongestSeconds { get; private set; }

	private double _sinceShown;

	/// <summary>One drawn frame of <paramref name="seconds"/> in which <paramref name="decoded"/> film frames were due.</summary>
	public void Note(int decoded, double seconds)
	{
		_sinceShown += seconds;
		if (decoded <= 0)
		{
			return;
		}

		if (Shown > 0)
		{
			LongestSeconds = System.Math.Max(LongestSeconds, _sinceShown);
			if (_sinceShown >= SeenSeconds)
			{
				++SeenWaits;
			}

			if (_sinceShown >= StillSeconds)
			{
				++StillWaits;
			}
		}

		++Shown;
		PassedOver += decoded - 1;
		_sinceShown = 0.0;
	}

	public override readonly string ToString() => string.Create(System.Globalization.CultureInfo.InvariantCulture,
		$"{Shown} pictures shown, {PassedOver} passed over, {SeenWaits} waits over {SeenSeconds * 1000.0:F0} ms, " +
		$"{StillWaits} over {StillSeconds * 1000.0:F0} ms, longest {LongestSeconds * 1000.0:F0} ms");
}
