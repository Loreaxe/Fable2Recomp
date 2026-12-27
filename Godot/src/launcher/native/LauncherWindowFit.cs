using Godot;

namespace Refii.Launcher.Native;

/// <summary>
/// Puts the launcher's window onto the screen where it does not fit on it. The window opens at a fixed
/// size, and on a Steam Deck's 1280x800 desktop the lower part, with the Play buttons, was off the screen.
/// </summary>
public static class LauncherWindowFit
{
	/// <summary>Whether a window of this size, borders included, is larger than the free part of the screen.</summary>
	public static bool IsTooLarge(Vector2I window, Vector2I free) =>
		free.X > 0 && free.Y > 0 && (window.X > free.X || window.Y > free.Y);

	/// <summary>
	/// Shrinks the launcher's window onto the screen when it is too large, then maximizes it. The size comes
	/// first because maximizing is only a request to the window manager: without one, or with one that does
	/// not answer, the window would keep its lower part off the screen. A window that fits stays as it is.
	/// </summary>
	/// <param name="window">The launcher's window. Set through the node, so that its contents scale along.</param>
	public static void Apply(Window window)
	{
		if (window.Mode != Window.ModeEnum.Windowed)
		{
			return;
		}

		Rect2I free = DisplayServer.ScreenGetUsableRect(window.CurrentScreen);
		if (IsTooLarge(window.GetSizeWithDecorations(), free.Size))
		{
			window.Size = free.Size;
			window.Position = free.Position;
			window.Mode = Window.ModeEnum.Maximized;
		}
	}
}
