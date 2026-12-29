namespace Refii.Titles.Fable3;

using System;

/// <summary>
/// WHAT STANDS IN THE BLACK while the M key opens the world map: the game's last picture. The guest
/// fades to black, makes the Sanctuary's screen current and enters the map behind it, about a second in
/// all, and only then fades in. The fade is the guest's and stays so (nothing here writes it); this
/// only says how much of the held picture is drawn in the black's place.
/// </summary>
/// <remarks>
/// The picture follows the guest's own fade: it comes up over the same picture live, and goes as the
/// black would have gone, over the map. While the map's table still waits for a model the picture stays
/// in full, up to <see cref="WaitLimit"/>. It is only for a map that opens: the picture is asked for at
/// the key (<see cref="Ask"/>), and unless the guest's toggle follows (<see cref="Opened"/>; a refused key
/// never calls it) the fade is drawn as ever. Pure: the caller gives the time.
/// </remarks>
public sealed class Fable3MapHold
{
	/// <summary>Seconds from the key within which the guest's toggle and its fade must begin.</summary>
	public const double AskLimit = 1.5;

	/// <summary>Seconds a picture may stand in all; after them the guest's own black shows again.</summary>
	public const double HoldLimit = 8.0;

	/// <summary>Seconds a presented table may keep the picture up for models it still loads.</summary>
	public const double WaitLimit = 3.0;

	/// <summary>Seconds the picture takes to go when the guest's fade went without it.</summary>
	public const double RampSeconds = 0.25;

	/// <summary>The most one frame counts for in the ramp: a long frame does not cut the picture off.</summary>
	private const double LongestStep = 0.05;

	private enum Phase { Idle, Asked, Held }

	private Phase _phase;
	private bool _opened;
	private double _since;
	private double _last;
	private double _mapSince;
	private float _alpha;

	/// <summary>Whether a picture is wanted or standing.</summary>
	public bool Active => _phase != Phase.Idle;

	/// <summary>The key was pressed. False while a hold stands or its map is on the way (a second press).</summary>
	public bool Ask(double now)
	{
		if (_phase == Phase.Held || (_phase == Phase.Asked && _opened))
		{
			return false;
		}

		_phase = Phase.Asked;
		_opened = false;
		_since = _last = now;
		_mapSince = -1.0;
		_alpha = 0f;
		return true;
	}

	/// <summary>The guest called its world map toggle.</summary>
	public void Opened()
	{
		if (_phase == Phase.Asked)
		{
			_opened = true;
		}
	}

	/// <summary>Lets go at once.</summary>
	public void Drop()
	{
		_phase = Phase.Idle;
		_alpha = 0f;
	}

	/// <summary>
	/// One frame: how much of the picture is drawn in the fade's place, 0 when the fade is drawn as it is.
	/// </summary>
	/// <param name="now">Seconds, on any steady clock.</param>
	/// <param name="fade">The guest's fade, 0 clear to 1 covering.</param>
	/// <param name="picture">Whether the picture was read back.</param>
	/// <param name="mapUp">Whether the guest presents the map's table.</param>
	/// <param name="mapReady">Whether every piece of it has its model.</param>
	public float Step(double now, float fade, bool picture, bool mapUp, bool mapReady)
	{
		double step = Math.Clamp(now - _last, 0.0, LongestStep);
		_last = now;
		if (_phase == Phase.Asked)
		{
			if (now - _since > AskLimit)
			{
				Drop();
			}
			else if (_opened && picture && fade > 0f)
			{
				_phase = Phase.Held;
				_since = now;
			}
		}

		if (_phase != Phase.Held)
		{
			return 0f;
		}

		if (now - _since > HoldLimit)
		{
			Drop();
			return 0f;
		}

		if (mapUp && _mapSince < 0.0)
		{
			_mapSince = now;
		}

		float target = Math.Clamp(fade, 0f, 1f);
		if (mapUp && !mapReady && now - _mapSince <= WaitLimit)
		{
			target = Math.Max(target, _alpha);
		}

		_alpha = target >= _alpha ? target : Math.Max(target, _alpha - (float)(step / RampSeconds));
		if (_alpha <= 0f)
		{
			Drop();
		}

		return _alpha;
	}
}
