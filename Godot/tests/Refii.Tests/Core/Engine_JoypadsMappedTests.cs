namespace Refii.Tests.Core;

using System;
using System.IO;
using System.Linq;
using GdUnit4;
using static GdUnit4.Assertions;
using Refii.Core;

/// <summary>
/// Which connected joypads the game takes as gamepads (Engine_Joypads.Mapped). Godot's
/// <c>Input.IsJoyKnown</c> is false for a joypad on the fallback mapping, which Android gives to every
/// pad its list does not name: read alone it left such a pad driving pad 0 without holding it, so the
/// menus stayed touch menus and pad 0's rumble went to the tablet's own vibrator.
/// </summary>
[TestSuite]
public class Engine_JoypadsMappedTests
{
	[TestCase]
	public void AFallbackMappedJoypadIsAGamepadWhereThePlatformMapsIt()
	{
		// Android: Godot says "not known", the pad still arrives with the standard buttons.
		AssertThat(Engine_Joypads.Mapped(dummy: false, godotKnown: false, fallbackMapping: true)).IsTrue();
		// A desktop joystick with no mapping sends raw buttons: it stays out of the seats.
		AssertThat(Engine_Joypads.Mapped(dummy: false, godotKnown: false, fallbackMapping: false)).IsFalse();
	}

	[TestCase]
	public void AJoypadGodotKnowsAndTheDummyAreGamepadsEverywhere()
	{
		AssertThat(Engine_Joypads.Mapped(dummy: false, godotKnown: true, fallbackMapping: false)).IsTrue();
		AssertThat(Engine_Joypads.Mapped(dummy: false, godotKnown: true, fallbackMapping: true)).IsTrue();
		AssertThat(Engine_Joypads.Mapped(dummy: true, godotKnown: false, fallbackMapping: false)).IsTrue();
	}

	/// <summary>Every reader asks Engine_Joypads: Godot's own answer read elsewhere would bring the fault back.</summary>
	[TestCase]
	public void OnlyTheRosterReadsGodotsOwnAnswer()
	{
		if (RepoRoot() is not { } root)
		{
			return;
		}

		string src = Path.Combine(root, "Godot", "src");
		string[] readers = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
			.Where(file => File.ReadAllText(file).Contains("Input.IsJoyKnown(", StringComparison.Ordinal))
			.Select(file => Path.GetRelativePath(src, file).Replace(Path.DirectorySeparatorChar, '/'))
			.ToArray();
		AssertThat(readers).IsEqual(new[] { "Engine/core/Engine_Joypads.cs" });

		string roster = File.ReadAllText(Path.Combine(src, "Engine", "core", "Engine_Joypads.cs"));
		AssertThat(roster.Contains(
			"Mapped(Engine_DummyJoypad.Is(joypad), Input.IsJoyKnown(joypad), FallbackMapping)",
			StringComparison.Ordinal)).IsTrue();
		AssertThat(roster.Contains("bool FallbackMapping => Engine_Platform.IsAndroid;", StringComparison.Ordinal)).IsTrue();
	}

	private static string? RepoRoot()
	{
		string? at = AppContext.BaseDirectory;
		for (int i = 0; i < 12 && at != null; i++)
		{
			if (File.Exists(Path.Combine(at, "Godot", "project.godot")) && Directory.Exists(Path.Combine(at, "Fable2")))
			{
				return at;
			}

			at = Path.GetDirectoryName(at);
		}

		return null;
	}
}
