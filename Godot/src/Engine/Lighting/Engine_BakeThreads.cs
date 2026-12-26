using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Refii.Lighting;

/// <summary>
/// The background bake threads that have not ended yet, so the exit can wait for them
/// (<see cref="Engine_LevelShadowPrebuild.StopForExit"/>). Each may own a local rendering device.
/// </summary>
internal sealed class Engine_BakeThreads
{
	/// <summary>How long one wait on a thread lasts before <c>betweenWaits</c> runs again.</summary>
	private const int SliceMs = 10;

	private readonly List<Thread> _running = new();

	/// <summary>How many threads have started and not ended.</summary>
	public int Count
	{
		get
		{
			lock (_running)
			{
				return _running.Count;
			}
		}
	}

	/// <summary>Before <paramref name="thread"/> starts.</summary>
	public void Started(Thread thread)
	{
		lock (_running)
		{
			_running.Add(thread);
		}
	}

	/// <summary>The last thing <paramref name="thread"/> does.</summary>
	public void Ended(Thread thread)
	{
		lock (_running)
		{
			_running.Remove(thread);
		}
	}

	/// <summary>
	/// Waits until every thread has ended, <paramref name="timeoutMs"/> in all. <paramref name="betweenWaits"/>
	/// runs before each short wait, for whatever a waiting thread needs from the caller to end.
	/// The calling thread itself is never waited for.
	/// </summary>
	/// <returns>False when a thread was still running after the wait.</returns>
	public bool WaitForAll(int timeoutMs, Action? betweenWaits = null)
	{
		Thread[] running;
		lock (_running)
		{
			running = _running.ToArray();
		}

		var wait = Stopwatch.StartNew();
		foreach (Thread thread in running)
		{
			if (thread == Thread.CurrentThread)
			{
				continue;
			}

			while (true)
			{
				betweenWaits?.Invoke();
				long left = timeoutMs - wait.ElapsedMilliseconds;
				// A thread listed before its Start() is not waited for: it has no device yet, and
				// Join on it would throw.
				if ((thread.ThreadState & System.Threading.ThreadState.Unstarted) != 0 ||
					thread.Join((int)Math.Clamp(left, 0, SliceMs)))
				{
					break;
				}

				if (left <= 0)
				{
					return false;
				}
			}
		}

		return true;
	}
}
