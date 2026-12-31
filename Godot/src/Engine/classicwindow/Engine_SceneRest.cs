using System;

namespace Refii.ClassicWindow;

/// <summary>
/// When Godot's scene behind the game's own picture may give its textures back
/// (<see cref="Refii.Textures.Engine_SceneTextureRest"/>). The rule only; <see cref="Refii.Game.GameClassicWindow"/> applies it.
/// </summary>
public sealed class Engine_SceneRest
{
	/// <summary>
	/// After Godot drew the scene, the picture has to stand this long before the textures go again: photo mode, or
	/// a driver that stops and comes back, shall not make them go to and fro.
	/// </summary>
	public const double SettleSeconds = 10.0;

	/// <summary>A level counts as shown by Godot after this long: between two load screens there may be a frame without either.</summary>
	public const double NeedSeconds = 0.2;

	/// <summary>What a frame knows.</summary>
	/// <param name="Active">The session shows the game's own picture, or will as soon as there is a level.</param>
	/// <param name="HasWorld">A level is up.</param>
	/// <param name="Covered">The load screen is up, over the level's build or until the game draws it.</param>
	/// <param name="Shown">The game's own picture is on screen.</param>
	/// <param name="TwoPlayers">Two players at this machine: Godot draws the split views, and hybrid splits at any moment.</param>
	public readonly record struct Frame(bool Active, bool HasWorld, bool Covered, bool Shown, bool TwoPlayers);

	private double _shown;
	private double _needed;

	/// <summary>Whether the textures may be small. True at the start: the first level is loaded for the game's own picture.</summary>
	public bool Resting { get; private set; } = true;

	/// <summary>Takes one frame in; returns <see cref="Resting"/>.</summary>
	public bool Step(in Frame frame, double delta)
	{
		double step = Math.Clamp(delta, 0.0, Engine_ClassicWindow.LongestStep);
		_needed = frame.HasWorld && !frame.Covered && !frame.Shown ? _needed + step : 0.0;
		if (!frame.Active || frame.TwoPlayers || _needed >= NeedSeconds)
		{
			_shown = 0.0;
			return Resting = false;
		}
		_shown = frame.Shown ? _shown + step : 0.0;
		return Resting |= _shown >= SettleSeconds;
	}
}
