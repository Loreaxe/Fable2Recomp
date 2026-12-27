using System;
using Godot;

namespace Refii.Launcher.Pad;

/// <summary>A way to move the selection.</summary>
public enum LauncherPadDirection
{
	None,
	Up,
	Down,
	Left,
	Right,
}

/// <summary>
/// The direction the D-pad or the left stick holds, and when holding it moves again.
/// </summary>
public sealed class LauncherPadHeld
{
	private const float PressAt = 0.5f;
	private const float ReleaseAt = 0.35f;
	private const double FirstRepeat = 0.45;
	private const double NextRepeat = 0.11;

	private double _untilRepeat;

	/// <summary>The direction held now.</summary>
	public LauncherPadDirection Direction { get; private set; }

	/// <summary>The direction a D-pad button means.</summary>
	public static LauncherPadDirection FromButton(JoyButton button) => button switch
	{
		JoyButton.DpadUp => LauncherPadDirection.Up,
		JoyButton.DpadDown => LauncherPadDirection.Down,
		JoyButton.DpadLeft => LauncherPadDirection.Left,
		JoyButton.DpadRight => LauncherPadDirection.Right,
		_ => LauncherPadDirection.None,
	};

	/// <summary>
	/// The direction of the left stick. It takes a clear push to start one and a clear return to end
	/// it, so a stick resting near the edge does not move the selection back and forth.
	/// </summary>
	public static LauncherPadDirection FromStick(Vector2 stick, LauncherPadDirection held)
	{
		float along = held switch
		{
			LauncherPadDirection.Up => -stick.Y,
			LauncherPadDirection.Down => stick.Y,
			LauncherPadDirection.Left => -stick.X,
			LauncherPadDirection.Right => stick.X,
			_ => 0.0f,
		};
		float across = held is LauncherPadDirection.Up or LauncherPadDirection.Down
			? MathF.Abs(stick.X)
			: MathF.Abs(stick.Y);
		if (along >= ReleaseAt && across < along + 0.2f)
		{
			return held;
		}

		if (MathF.Max(MathF.Abs(stick.X), MathF.Abs(stick.Y)) < PressAt)
		{
			return LauncherPadDirection.None;
		}

		return MathF.Abs(stick.X) > MathF.Abs(stick.Y)
			? (stick.X < 0.0f ? LauncherPadDirection.Left : LauncherPadDirection.Right)
			: (stick.Y < 0.0f ? LauncherPadDirection.Up : LauncherPadDirection.Down);
	}

	/// <summary>Holds <paramref name="direction"/>; true when that is a new push, which moves at once.</summary>
	public bool Hold(LauncherPadDirection direction)
	{
		if (direction == Direction)
		{
			return false;
		}

		Direction = direction;
		_untilRepeat = FirstRepeat;
		return direction != LauncherPadDirection.None;
	}

	/// <summary>Advances the hold; true when it moves again.</summary>
	public bool Tick(double delta)
	{
		if (Direction == LauncherPadDirection.None)
		{
			return false;
		}

		_untilRepeat -= delta;
		if (_untilRepeat > 0.0)
		{
			return false;
		}

		_untilRepeat = NextRepeat;
		return true;
	}
}
