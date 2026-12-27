using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Godot;
using Refii.Core;
using Refii.Launcher;
using Refii.Launcher.Core;
using Refii.Launcher.Pad;
using static GdUnit4.Assertions;

namespace Refii.Tests.Launcher;

/// <summary>The rules of the launcher's controller support, without a window or a controller.</summary>
[TestSuite]
public class LauncherPadTests
{
	private static readonly LauncherPadDirection[] Directions =
	{
		LauncherPadDirection.Up, LauncherPadDirection.Down, LauncherPadDirection.Left, LauncherPadDirection.Right,
	};

	[TestCase]
	public void Neighbour_IsTheNextOneAhead_NotTheOneBeside()
	{
		var from = new Rect2(0, 0, 100, 30);
		Rect2[] others = { new(110, 2, 100, 30), new(0, 40, 100, 30), new(0, 80, 100, 30), new(150, 32, 100, 30) };

		AssertThat(LauncherPadNeighbours.Choose(from, others, LauncherPadDirection.Down)).IsEqual(1);
		AssertThat(LauncherPadNeighbours.Choose(from, others, LauncherPadDirection.Right)).IsEqual(0);
		AssertThat(LauncherPadNeighbours.Choose(from, others, LauncherPadDirection.Up)).IsEqual(-1);
		AssertThat(LauncherPadNeighbours.Choose(from, others, LauncherPadDirection.Left)).IsEqual(-1);
	}

	[TestCase]
	public void Neighbour_StraightOnly_LeavesOutWhatLiesAside()
	{
		var from = new Rect2(0, 0, 100, 30);
		Rect2[] others = { new(200, 60, 50, 30) };

		AssertThat(LauncherPadNeighbours.Choose(from, others, LauncherPadDirection.Right)).IsEqual(0);
		AssertThat(LauncherPadNeighbours.Choose(from, others, LauncherPadDirection.Right, straightOnly: true)).IsEqual(-1);
	}

	/// <summary>The page at 1280x800: the menu row, the two edge tabs, two cards with a menu and a button each.</summary>
	[TestCase]
	public void NextRow_KeepsASwitchAtTheEndOfItsRow()
	{
		// The launcher's display settings: a limit's slider, the FPS switch at the far right, a wide list.
		var slider = new Rect2(1163, 766, 119, 16);
		Rect2[] below = { new(1163, 826, 196, 28), new(1315, 788, 44, 28), new(1163, 734, 119, 16) };

		AssertThat(LauncherPadNeighbours.NextRow(slider, below, LauncherPadDirection.Down)).ContainsExactly(1);
		AssertThat(LauncherPadNeighbours.NextRow(slider, below, LauncherPadDirection.Up)).ContainsExactly(2);
	}

	[TestCase]
	public void EveryControlOfThePage_IsReachedFromEveryOther()
	{
		Rect2[] page =
		{
			new(30, 50, 80, 26), new(118, 50, 50, 26), new(176, 50, 60, 26),
			new(0, 406, 30, 88), new(1410, 406, 30, 88),
			new(250, 770, 34, 28), new(40, 820, 244, 44),
			new(528, 770, 34, 28), new(318, 820, 244, 44),
		};
		for (int start = 0; start < page.Length; start++)
		{
			var reached = new HashSet<int> { start };
			var open = new Queue<int>(reached);
			while (open.TryDequeue(out int at))
			{
				List<int> others = Enumerable.Range(0, page.Length).Where(i => i != at).ToList();
				foreach (LauncherPadDirection direction in Directions)
				{
					int next = LauncherPadNeighbours.Choose(page[at], others.Select(i => page[i]).ToList(), direction);
					if (next >= 0 && reached.Add(others[next]))
					{
						open.Enqueue(others[next]);
					}
				}
			}

			AssertThat(reached.Count).IsEqual(page.Length);
		}
	}

	[TestCase]
	public void Start_IsTheLastPlayedTitle_WhenItCanBePlayed()
	{
		AssertThat(LauncherPadStart.Choose(
			new[]
			{
				(Engine_Title.Fable2, TitleCardActionKind.Play, true),
				(Engine_Title.Fable3, TitleCardActionKind.Play, true),
			},
			Engine_Title.Fable3)).IsEqual(Engine_Title.Fable3);
	}

	[TestCase]
	public void Start_IsAPlayableTitle_BeforeTheLastPlayedOneThatIsNot()
	{
		AssertThat(LauncherPadStart.Choose(
			new[]
			{
				(Engine_Title.Fable2, TitleCardActionKind.Play, true),
				(Engine_Title.Fable3, TitleCardActionKind.Install, true),
			},
			Engine_Title.Fable3)).IsEqual(Engine_Title.Fable2);
	}

	[TestCase]
	public void Start_IsNothing_WhileNoButtonDoesAnything()
	{
		AssertThat(LauncherPadStart.Choose(
			new[] { (Engine_Title.Fable2, TitleCardActionKind.None, false) }, Engine_Title.Fable2)).IsNull();
	}

	[TestCase]
	public void Gate_StaysShutAfterTheGame_UntilTheButtonIsUp()
	{
		var gate = new LauncherPadGate();
		gate.Update(gameRunning: false, windowInBackground: false, anyButtonDown: true);
		AssertThat(gate.Open).IsTrue();

		gate.Update(gameRunning: true, windowInBackground: false, anyButtonDown: false);
		AssertThat(gate.Open).IsFalse();
		gate.Update(gameRunning: false, windowInBackground: false, anyButtonDown: true);
		AssertThat(gate.Open).IsFalse();
		gate.Update(gameRunning: false, windowInBackground: false, anyButtonDown: false);
		AssertThat(gate.Open).IsTrue();

		gate.Update(gameRunning: false, windowInBackground: true, anyButtonDown: false);
		AssertThat(gate.Open).IsFalse();
	}

	[TestCase]
	public void Stick_NeedsAClearPush_AndHoldsUntilItIsBack()
	{
		AssertThat(LauncherPadHeld.FromStick(new Vector2(0.3f, 0.4f), LauncherPadDirection.None)).IsEqual(LauncherPadDirection.None);
		AssertThat(LauncherPadHeld.FromStick(new Vector2(0.1f, 0.6f), LauncherPadDirection.None)).IsEqual(LauncherPadDirection.Down);
		AssertThat(LauncherPadHeld.FromStick(new Vector2(0.1f, 0.4f), LauncherPadDirection.Down)).IsEqual(LauncherPadDirection.Down);
		AssertThat(LauncherPadHeld.FromStick(new Vector2(0.1f, 0.2f), LauncherPadDirection.Down)).IsEqual(LauncherPadDirection.None);
		AssertThat(LauncherPadHeld.FromStick(new Vector2(-0.9f, 0.1f), LauncherPadDirection.Down)).IsEqual(LauncherPadDirection.Left);
	}

	[TestCase]
	public void Held_MovesOnce_ThenRepeats()
	{
		var held = new LauncherPadHeld();
		AssertThat(held.Hold(LauncherPadDirection.Down)).IsTrue();
		AssertThat(held.Hold(LauncherPadDirection.Down)).IsFalse();
		AssertThat(held.Tick(0.2)).IsFalse();
		AssertThat(held.Tick(0.3)).IsTrue();
		AssertThat(held.Tick(0.05)).IsFalse();
		AssertThat(held.Tick(0.07)).IsTrue();
		AssertThat(held.Hold(LauncherPadDirection.None)).IsFalse();
		AssertThat(held.Tick(10.0)).IsFalse();
	}

	[TestCase]
	public void Memory_FindsTheRebuiltRow_BeforeANearerStranger()
	{
		var left = new LauncherPadMemory(new Rect2(100, 100, 60, 30), "Button", "Reset");
		LauncherPadMemory[] now =
		{
			new(new Rect2(100, 130, 60, 30), "Button", "Other"),
			new(new Rect2(100, 160, 60, 30), "Button", "Reset"),
			new(new Rect2(100, 101, 60, 30), "CheckBox", string.Empty),
		};

		AssertThat(left.Find(now)).IsEqual(1);
		AssertThat(left.Find(System.Array.Empty<LauncherPadMemory>())).IsEqual(-1);
	}

	[TestCase]
	public void SliderStep_IsAWholeNumberOfSteps()
	{
		AssertThat(LauncherPadAdjust.SliderStep(0, 1, 0.01)).IsEqualApprox(0.02, 1e-9);
		AssertThat(LauncherPadAdjust.SliderStep(0, 4, 1)).IsEqual(1.0);
		AssertThat(LauncherPadAdjust.SliderStep(0, 100, 0)).IsEqual(2.5);
	}
}
