using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using GdUnit4;
using Refii.Core;
using Refii.Lighting;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// The exit waits for the background lighting bake (<see cref="Engine_LevelShadowPrebuild.StopForExit"/>):
/// the bake owns a rendering device of its own, and the graphics driver crashes when the engine shuts
/// down while that device is still in use.
/// </summary>
[TestSuite]
public sealed class BakeExitTests
{
	private static string FileText(string repoPath, [CallerFilePath] string source = "") =>
		File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "../../..", repoPath))).Replace("\r\n", "\n");

	private static Thread Tracked(Engine_BakeThreads threads, ThreadStart body)
	{
		Thread? thread = null;
		thread = new Thread(() =>
		{
			try
			{
				body();
			}
			finally
			{
				threads.Ended(thread!);
			}
		})
		{
			IsBackground = true,
		};
		threads.Started(thread);
		return thread;
	}

	[TestCase]
	public void TheWaitEndsWhenACancelledBakeEnds()
	{
		var threads = new Engine_BakeThreads();
		int cancelled = 0;
		Thread bake = Tracked(threads, () => SpinWait.SpinUntil(() => Volatile.Read(ref cancelled) != 0, 10000));
		bake.Start();
		AssertThat(threads.Count).IsEqual(1);

		Volatile.Write(ref cancelled, 1);
		AssertThat(threads.WaitForAll(5000)).IsTrue();
		AssertThat(bake.IsAlive).IsFalse();
		AssertThat(threads.Count).IsEqual(0);
	}

	[TestCase]
	public void ABakeThatDoesNotEndIsGivenUpAfterTheTimeout()
	{
		var threads = new Engine_BakeThreads();
		using var release = new ManualResetEventSlim(false);
		Thread bake = Tracked(threads, () => release.Wait(10000));
		bake.Start();

		var wait = System.Diagnostics.Stopwatch.StartNew();
		AssertThat(threads.WaitForAll(120)).IsFalse();
		AssertThat(wait.ElapsedMilliseconds).IsGreaterEqual(100L);
		AssertThat(wait.ElapsedMilliseconds).IsLess(3000L);

		release.Set();
		AssertThat(threads.WaitForAll(5000)).IsTrue();
	}

	[TestCase]
	public void NothingRunningAndAThreadNotStartedYetAreNotWaitedFor()
	{
		var threads = new Engine_BakeThreads();
		AssertThat(threads.WaitForAll(0)).IsTrue();

		Thread notStarted = Tracked(threads, () => { });
		AssertThat(threads.WaitForAll(50)).IsTrue();
		notStarted.Start();
		AssertThat(threads.WaitForAll(5000)).IsTrue();
	}

	/// <summary>A bake about to bind its result waits for the main thread to run the upload; at exit no frame comes to run it.</summary>
	[TestCase]
	public void ABakeWaitingForAMainThreadUploadIsReleasedUnrun()
	{
		using var pacer = new Engine_ServerSyncs.GpuUploadPacer();
		pacer.MarkMainThread();
		var threads = new Engine_BakeThreads();
		int uploaded = 0;
		Thread bake = Tracked(threads, () => pacer.RunGpuUpload(4096L, () => Interlocked.Increment(ref uploaded)));
		bake.Start();
		AssertThat(SpinWait.SpinUntil(() => pacer.PendingWorkerUploads == 1, 5000)).IsTrue();

		// Without the release the wait runs out with the bake still parked.
		AssertThat(threads.WaitForAll(60)).IsFalse();
		AssertThat(threads.WaitForAll(5000, pacer.ReleaseWorkerGpuUploads)).IsTrue();
		AssertThat(uploaded).IsEqual(0);
		AssertThat(pacer.PendingWorkerUploads).IsEqual(0);
	}

	/// <summary>The call that makes the wait happen: the assets autoload leaves the tree only when the program closes.</summary>
	[TestCase]
	public void TheAssetsAutoloadStopsTheBakeBeforeItsArchivesGo()
	{
		string assets = FileText("Godot/src/Engine/Engine_GameAssets.cs");
		int exit = assets.IndexOf("public override void _ExitTree()", System.StringComparison.Ordinal);
		int stop = assets.IndexOf("Engine_LevelShadowPrebuild.StopForExit();", exit, System.StringComparison.Ordinal);
		int dispose = assets.IndexOf("previous?.Dispose();", exit, System.StringComparison.Ordinal);
		AssertThat(exit).IsGreaterEqual(0);
		AssertThat(stop).IsGreater(exit);
		AssertThat(dispose).IsGreater(stop);

		string prebuild = FileText("Godot/src/Engine/Lighting/Engine_LevelShadowPrebuild.cs");
		AssertThat(prebuild).Contains("RunningBakes.Started(bakeThread);\n\t\tbakeThread.Start();");
		AssertThat(prebuild).Contains("RunningBakes.Ended(Thread.CurrentThread);");
	}
}
