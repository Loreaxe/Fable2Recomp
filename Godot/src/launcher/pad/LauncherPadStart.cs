using System.Collections.Generic;
using Refii.Core;

namespace Refii.Launcher.Pad;

/// <summary>Which title's button is selected first.</summary>
public static class LauncherPadStart
{
	/// <summary>
	/// The title whose card button a controller starts on: the one last played when it can be played,
	/// else the first that can, else the first whose button does anything. Null when none does.
	/// </summary>
	public static Engine_Title? Choose(
		IReadOnlyList<(Engine_Title Title, TitleCardActionKind Action, bool Enabled)> cards,
		Engine_Title lastPlayed)
	{
		Engine_Title? playable = null;
		Engine_Title? usable = null;
		foreach ((Engine_Title title, TitleCardActionKind action, bool enabled) in cards)
		{
			if (!enabled)
			{
				continue;
			}

			if (action == TitleCardActionKind.Play)
			{
				if (title == lastPlayed)
				{
					return title;
				}

				playable ??= title;
			}

			if (usable is null || title == lastPlayed)
			{
				usable = title;
			}
		}

		return playable ?? usable;
	}
}
