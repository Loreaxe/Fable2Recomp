using System.IO;
using System.Runtime.CompilerServices;
using GdUnit4;
using Refii.Game;
using Refii.Host;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// How long the guest's teardown waits for its threads (GameSession.ShutdownWithinMs, hostcore's
/// RefiiHostShutdownWithin): the game child's process ends right after, so it does not sit out the 15 s
/// the native side allows a process that carries on.
/// </summary>
[TestSuite]
public sealed class GameShutdownBudgetTests
{
	private static string FileText(string repoPath, [CallerFilePath] string source = "") =>
		File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "../../..", repoPath))).Replace("\r\n", "\n");

	[TestCase]
	public void TheGameChildWaitsTheShortBudgetAndAProcessThatCarriesOnTheFullOne()
	{
		AssertThat(GameSession.ShutdownWithinMs(gameChild: true)).IsEqual(HostBridge.ProcessEndShutdownMs);
		AssertThat(GameSession.ShutdownWithinMs(gameChild: false)).IsLess(0);
		// Well past the runtime's own 200 ms grace for a guest that does stop, well under the full 15 s.
		AssertThat(HostBridge.ProcessEndShutdownMs).IsBetween(1000, 5000);
	}

	[TestCase]
	public void TheNativeSideBoundsTheWaitAndNeverPastItsOwnBudget()
	{
		string lifecycle = FileText("src/hostcore/src/lifecycle.cpp");
		AssertThat(lifecycle).Contains("REFII_HOST_ABI_EXPORT int RefiiHostShutdownWithin(char* out, std::size_t capacity,");
		AssertThat(lifecycle).Contains("return ShutdownHosted(out, capacity, kShutdownPumpBudget);");
		AssertThat(lifecycle).Contains("asked < kShutdownPumpBudget");
		AssertThat(lifecycle).Contains("hosted.app->StopGuest(budget, pending)");
		AssertThat(FileText("src/host/refii_app.h")).Contains("if (elapsed >= budget) {");

		string session = FileText("Godot/src/game/GameSession.cs");
		AssertThat(session).Contains("HostBridge.Shutdown(ShutdownWithinMs(GameChildProcess.IsChild))");

		// A host bridge built before the export existed still shuts down, with its own budget.
		string bridge = FileText("Godot/src/host/HostBridge.cs");
		AssertThat(bridge).Contains("catch (EntryPointNotFoundException)\n\t\t{\n\t\t\treturn RefiiHostShutdown(message, (nuint)message.Length);");
	}
}
