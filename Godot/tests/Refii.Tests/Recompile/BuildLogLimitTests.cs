#nullable enable

using System.IO;
using GdUnit4;
using Refii.Launcher.Recompile;
using static GdUnit4.Assertions;

namespace Refii.Tests.Recompile;

/// <summary>The build log used to grow with every build, to 148 MB on one PC.</summary>
[TestSuite]
public class BuildLogLimitTests
{
	[TestCase]
	public void ALogOverTheLimitStartsOverAndKeepsItsNewestPart()
	{
		string folder = Directory.CreateTempSubdirectory("refii-build-log").FullName;
		try
		{
			string log = Path.Combine(folder, "refii-launcher.log");
			GameCodeBuild.RollLog(log, 10);
			AssertThat(File.Exists(log + ".1")).IsFalse();

			File.WriteAllText(log, "0123456789");
			GameCodeBuild.RollLog(log, 10);
			AssertThat(File.ReadAllText(log)).IsEqual("0123456789");

			File.WriteAllText(log, "old lines, newest one");
			GameCodeBuild.RollLog(log, 10);
			AssertThat(File.Exists(log)).IsFalse();
			AssertThat(File.ReadAllText(log + ".1")).IsEqual("newest one");

			File.WriteAllText(log, "a later log than that");
			GameCodeBuild.RollLog(log, 10);
			AssertThat(File.ReadAllText(log + ".1")).IsEqual(" than that");
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}
}
