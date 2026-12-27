namespace Refii.Launcher.Pad;

/// <summary>
/// Whether the launcher may listen to the controller. Godot reads controllers whatever window is in
/// front, so without this A would press the launcher's buttons behind the running game.
/// </summary>
public sealed class LauncherPadGate
{
	private bool _waitForRelease;

	/// <summary>Whether the launcher listens now.</summary>
	public bool Open { get; private set; } = true;

	/// <summary>
	/// States the present. After the game or another window had the controller, the gate opens once
	/// every button is up: the press that quit the game must not also press Play.
	/// </summary>
	public void Update(bool gameRunning, bool windowInBackground, bool anyButtonDown)
	{
		if (gameRunning || windowInBackground)
		{
			_waitForRelease = true;
			Open = false;
			return;
		}

		if (_waitForRelease && anyButtonDown)
		{
			return;
		}

		_waitForRelease = false;
		Open = true;
	}
}
