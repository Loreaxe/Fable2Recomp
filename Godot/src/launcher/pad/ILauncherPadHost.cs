using Godot;

namespace Refii.Launcher.Pad;

/// <summary>What the controller support asks of the launcher.</summary>
public interface ILauncherPadHost
{
	/// <summary>Whether the game runs and the controller is its own.</summary>
	bool GameHasPad { get; }

	/// <summary>Whether a key binding waits for its new key.</summary>
	bool IsCapturingKey { get; }

	/// <summary>The control to start on, or null when no card button does anything now.</summary>
	Control? StartControl { get; }

	/// <summary>The drawer with news and credits, and its tabs.</summary>
	(Control Drawer, TabBar Tabs) News { get; }

	/// <summary>The drawer with settings, mods, installs, saves and updates, and its tabs.</summary>
	(Control Drawer, TabBar Tabs) Management { get; }

	/// <summary>Stops waiting for a new key.</summary>
	void CancelKeyCapture();

	/// <summary>Slides <paramref name="drawer"/> away.</summary>
	void CloseDrawer(Control drawer);
}
