using System;
using GdUnit4;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// The open list learns which screen it is from the manager's presentation-to-screen map. The guest reuses
/// addresses, so a map read after the follow named the dye page as Items and left it grey.
/// </summary>
[TestSuite]
public sealed class ScreenOwnersOrderTests
{
	[TestCase]
	public void TheScreenMapIsReadBeforeTheListsFollow()
	{
		string ui = RepoSourceHelper.ReadGodotFile("src/Titles/Fable2/game/GameUi.cs");
		int read = ui.IndexOf("_screenOwners = manager?.Owned;", StringComparison.Ordinal);
		int follow = ui.IndexOf("FollowInGameUi(live);", StringComparison.Ordinal);
		AssertThat(read).IsGreater(0);
		AssertThat(follow).IsGreater(read);
		AssertThat(ui.IndexOf("_screenOwners = ", read + 1, StringComparison.Ordinal)).IsEqual(-1);
	}
}
