using System.Collections.Generic;
using Godot;

namespace Refii.Launcher.Pad;

/// <summary>
/// Where the selection last was. The panels rebuild their rows after most changes, so the control
/// itself is often gone; what stands in its place is then selected.
/// </summary>
/// <param name="Rect">Its place on the page.</param>
/// <param name="Kind">What kind of control it was.</param>
/// <param name="Text">Its caption, empty for one without.</param>
public readonly record struct LauncherPadMemory(Rect2 Rect, string Kind, string Text)
{
	/// <summary>
	/// The index of the candidate that stands in for it, or -1 without candidates: the nearest one,
	/// where one of the same kind and caption counts as much nearer than it is.
	/// </summary>
	public int Find(IReadOnlyList<LauncherPadMemory> candidates)
	{
		int best = -1;
		float bestDistance = float.MaxValue;
		for (int i = 0; i < candidates.Count; i++)
		{
			float distance = candidates[i].Rect.GetCenter().DistanceTo(Rect.GetCenter());
			if (candidates[i].Kind != Kind)
			{
				distance = (distance * 2.0f) + 40.0f;
			}
			else if (candidates[i].Text == Text)
			{
				distance *= 0.25f;
			}

			if (distance < bestDistance)
			{
				best = i;
				bestDistance = distance;
			}
		}

		return best;
	}
}
