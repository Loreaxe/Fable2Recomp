using System;
using System.Collections.Generic;
using Godot;

namespace Refii.Launcher.Pad;

/// <summary>Which control lies in a direction, from the controls' rectangles alone.</summary>
/// <remarks>
/// Godot has such a search, but it takes in every control of the window, those behind an open dialog
/// or under a drawer included.
/// </remarks>
public static class LauncherPadNeighbours
{
	/// <summary>
	/// The index of the best candidate from <paramref name="from"/> in <paramref name="direction"/>, or
	/// -1. A near one is better than a far one, and one straight ahead much better than one to the side;
	/// with <paramref name="straightOnly"/> one to the side does not count at all.
	/// </summary>
	public static int Choose(
		Rect2 from,
		IReadOnlyList<Rect2> candidates,
		LauncherPadDirection direction,
		bool straightOnly = false)
	{
		int best = -1;
		float bestScore = float.MaxValue;
		for (int i = 0; i < candidates.Count; i++)
		{
			if (Score(from, candidates[i], direction, straightOnly) is { } score && score < bestScore)
			{
				best = i;
				bestScore = score;
			}
		}

		return best;
	}

	/// <summary>
	/// The candidates of the nearest row (or column) ahead, for a list where no row may be passed over:
	/// a switch at the far end of its row would otherwise lose against the wide field below it.
	/// </summary>
	public static List<int> NextRow(
		Rect2 from, IReadOnlyList<Rect2> candidates, LauncherPadDirection direction)
	{
		bool vertical = direction is LauncherPadDirection.Up or LauncherPadDirection.Down;
		bool forward = direction is LauncherPadDirection.Down or LauncherPadDirection.Right;
		var ahead = new List<(int Index, float Near, float Middle)>();
		for (int i = 0; i < candidates.Count; i++)
		{
			if (Score(from, candidates[i], direction, straightOnly: false) is not null)
			{
				(float start, float end) = Along(candidates[i], vertical);
				ahead.Add((i, forward ? start : -end, (forward ? 1.0f : -1.0f) * (start + end) / 2.0f));
			}
		}

		var row = new List<int>();
		if (ahead.Count == 0)
		{
			return row;
		}

		(int Index, float Near, float Middle) first = ahead[0];
		foreach ((int Index, float Near, float Middle) candidate in ahead)
		{
			first = candidate.Middle < first.Middle ? candidate : first;
		}

		foreach ((int index, float near, _) in ahead)
		{
			if (near <= first.Middle)
			{
				row.Add(index);
			}
		}

		return row;
	}

	private static float? Score(Rect2 from, Rect2 to, LauncherPadDirection direction, bool straightOnly)
	{
		bool vertical = direction is LauncherPadDirection.Up or LauncherPadDirection.Down;
		bool forward = direction is LauncherPadDirection.Down or LauncherPadDirection.Right;

		(float fromNear, float fromFar) = Along(from, vertical);
		(float toNear, float toFar) = Along(to, vertical);
		if (!forward)
		{
			(fromNear, fromFar) = (-fromFar, -fromNear);
			(toNear, toFar) = (-toFar, -toNear);
		}

		// Ahead means it starts past the middle of where the selection is: two buttons of one row are
		// rarely exactly level, and neither is above the other.
		if (toNear < (fromNear + fromFar) / 2.0f)
		{
			return null;
		}

		(float sideStart, float sideEnd) = Along(from, !vertical);
		(float otherStart, float otherEnd) = Along(to, !vertical);
		float aside = MathF.Max(0.0f, MathF.Max(otherStart - sideEnd, sideStart - otherEnd));
		bool overlaps = otherStart < sideEnd && sideStart < otherEnd;
		if (straightOnly && !overlaps)
		{
			return null;
		}

		float ahead = MathF.Max(0.0f, toNear - fromFar);
		float centres = MathF.Abs((sideStart + sideEnd) - (otherStart + otherEnd)) / 2.0f;
		return ahead + (aside * 2.0f) + (centres * 0.1f);
	}

	private static (float Start, float End) Along(Rect2 rect, bool vertical) => vertical
		? (rect.Position.Y, rect.End.Y)
		: (rect.Position.X, rect.End.X);
}
