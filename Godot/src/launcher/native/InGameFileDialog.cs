using System;
using Godot;
using Refii.Launcher.Core;

namespace Refii.Launcher.Native;

/// <summary>
/// The file dialog drawn by the launcher itself, for a Linux screen that has no desktop to show one:
/// Steam's Gaming Mode, or a system without a file chooser service. It works with a controller.
/// </summary>
public static class InGameFileDialog
{
	/// <summary>
	/// Whether to use it. Gaming Mode shows the windows of one program only, so a dialog of the
	/// desktop's file chooser would open where nobody sees it.
	/// </summary>
	public static bool IsNeeded(bool isLinux, bool hasDesktopDialog, string? gamescopeDisplay, string? currentDesktop) =>
		isLinux &&
		(!hasDesktopDialog ||
			!string.IsNullOrEmpty(gamescopeDisplay) ||
			(currentDesktop ?? string.Empty).Contains("gamescope", StringComparison.OrdinalIgnoreCase));

	/// <summary>As above, for the screen the launcher is on.</summary>
	public static bool IsNeeded() => IsNeeded(
		OperatingSystem.IsLinux(),
		DisplayServer.HasFeature(DisplayServer.Feature.NativeDialogFile),
		System.Environment.GetEnvironmentVariable("GAMESCOPE_WAYLAND_DISPLAY"),
		System.Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"));

	/// <summary>Opens the dialog; <paramref name="finished"/> gets the chosen path, or null.</summary>
	public static void Show(
		string title, string[] filters, string directory, bool chooseDirectory, Action<string?> finished)
	{
		var dialog = new FileDialog
		{
			Title = title,
			Access = FileDialog.AccessEnum.Filesystem,
			FileMode = chooseDirectory ? FileDialog.FileModeEnum.OpenDir : FileDialog.FileModeEnum.OpenFile,
			UseNativeDialog = false,
			Filters = chooseDirectory ? Array.Empty<string>() : filters,
			Exclusive = true,
		};
		if (directory.Length != 0)
		{
			dialog.CurrentDir = directory;
		}

		bool done = false;
		void Finish(string? path)
		{
			if (done)
			{
				return;
			}

			done = true;
			dialog.QueueFree();
			finished(path);
		}

		dialog.FileSelected += path => Finish(path);
		dialog.DirSelected += path => Finish(path);
		dialog.Canceled += () => Finish(null);
		((SceneTree)Engine.GetMainLoop()).Root.AddChild(dialog);
		dialog.PopupCenteredClamped(
			new Vector2I(LauncherScale.Px(980), LauncherScale.Px(640)), fallbackRatio: 0.9f);
	}
}
