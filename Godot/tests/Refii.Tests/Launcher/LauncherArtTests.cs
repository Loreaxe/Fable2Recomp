using System.IO;
using System.Linq;
using GdUnit4;
using static GdUnit4.Assertions;

namespace Refii.Tests.Launcher;

/// <summary>Every launcher background we ship names its artist.</summary>
[TestSuite]
public sealed class LauncherArtTests
{
	[TestCase]
	public void EveryShippedBackgroundHasACredit()
	{
		string source = RepoSourceHelper.ReadGodotFile("src/Titles/Fable2/Fable2LauncherScreen.cs");
		string folder = Path.Combine(RepoSourceHelper.RepoRoot, "Godot", "assets", "launcher", "backgrounds");
		string[] pictures = Directory.GetFiles(folder, "*.png").Select(Path.GetFileNameWithoutExtension).ToArray()!;
		AssertThat(pictures.Length).IsGreater(0);
		foreach (string picture in pictures)
		{
			AssertThat(source.Contains($"[\"{picture}\"] = \"Art by ")).IsTrue();
		}
	}
}
