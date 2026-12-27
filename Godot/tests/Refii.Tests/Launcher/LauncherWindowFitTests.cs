using GdUnit4;
using Godot;
using Refii.Launcher.Native;
using static GdUnit4.Assertions;

namespace Refii.Tests.Launcher;

/// <summary>When the launcher's window is put onto a small screen.</summary>
[TestSuite]
public class LauncherWindowFitTests
{
	[TestCase]
	public void Window_IsTooLargeOnlyForASmallerScreen()
	{
		AssertThat(LauncherWindowFit.IsTooLarge(new Vector2I(1440, 840), new Vector2I(1280, 756))).IsTrue();
		AssertThat(LauncherWindowFit.IsTooLarge(new Vector2I(1440, 840), new Vector2I(1920, 1040))).IsFalse();
		AssertThat(LauncherWindowFit.IsTooLarge(new Vector2I(1440, 840), Vector2I.Zero)).IsFalse();
	}
}
