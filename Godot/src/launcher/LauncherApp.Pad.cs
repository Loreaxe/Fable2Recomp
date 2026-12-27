using Godot;
using Refii.Launcher.Pad;

namespace Refii.Launcher;

/// <summary>The launcher's side of its controller support (<see cref="LauncherPadNavigator"/>).</summary>
public partial class LauncherApp : ILauncherPadHost
{
	/// <summary>Called once the page is built, and only in the launcher's own process.</summary>
	private void AttachPad()
	{
		if (!Engine.IsEditorHint() && !Unattended)
		{
			AddChild(new LauncherPadNavigator(this, this));
		}
	}

	bool ILauncherPadHost.GameHasPad => _standingDownForGame;

	bool ILauncherPadHost.IsCapturingKey => _settingsPanel.IsCapturingKey;

	Control? ILauncherPadHost.StartControl => _launchDock?.PadStartControl(Refii.Core.Engine_Title.Active);

	(Control Drawer, TabBar Tabs) ILauncherPadHost.News => (_infoPanel, _infoTabs);

	(Control Drawer, TabBar Tabs) ILauncherPadHost.Management => (_settingsDrawer, _settingsTabs);

	void ILauncherPadHost.CancelKeyCapture() => _settingsPanel.CancelCaptureFromPad();

	void ILauncherPadHost.CloseDrawer(Control drawer)
	{
		if (drawer == _infoPanel)
		{
			DismissDrawer();
		}
		else
		{
			DismissSettingsDrawer();
		}
	}
}
