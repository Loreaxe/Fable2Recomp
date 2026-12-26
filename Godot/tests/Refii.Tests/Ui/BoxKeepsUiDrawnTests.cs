namespace Refii.Tests.Ui;

using System;
using GdUnit4;
using static GdUnit4.Assertions;
using Refii.Tests;
using Refii.Titles.Fable2;
using Refii.Ui;

/// <summary>
/// A box over the play keeps the UI viewport drawing (GitHub #180). An expression book used from
/// the Items page closes the pause menu and then opens the guest's MessageBox over screen 31 with
/// the modal latch at 1: nothing the pause and modal rule sees, and nothing in the bare HUD's dirty
/// key. Without the box in the overlay rule the viewport stayed undrawn, the box held the pad and
/// could not be seen, and the game looked frozen.
/// </summary>
[TestSuite]
public class BoxKeepsUiDrawnTests
{
	private const uint Box = 0x40554CD0u;

	[BeforeTest]
	public void Reset() => Engine_UiDisplayBoxes.Clear();

	[AfterTest]
	public void Leave() => Engine_UiDisplayBoxes.Clear();

	private static UiViewportDemand DemandInPlay(bool anyOverlay) => Engine_UiViewportController.ResolveDemand(
		concealedOrCovered: false,
		inGame: true,
		frontEndActive: false,
		anyOverlayOrMenuVisible: anyOverlay,
		hasBareHudVisible: true,
		hasWorldMarks: false,
		hasModPieces: false);

	[TestCase]
	public void TheLearnedBoxOverThePlayIsNoPauseAndNoModalToTheOldRule()
	{
		// What the guest states while the box of the expression book is up: the in-game screen,
		// no pause menu, the latch at its resting 1.
		var overThePlay = new Engine_UiModel.PauseState(31u, 0u, 1u, 0u);
		AssertThat(GameUi.IsPauseOrModalOpen(false, overThePlay)).IsFalse();
		AssertThat(GameUi.IsPauseOrModalOpen(true, overThePlay)).IsFalse();

		// And with nothing else, the bare HUD is drawn only when the HUD itself changes.
		AssertThat(DemandInPlay(GameUi.BoxKeepsUiDrawn(false, false, 0))).IsEqual(UiViewportDemand.DirtyTracked);
	}

	[TestCase]
	public void TheGuestsMessageBoxKeepsTheUiDrawn()
	{
		var boxes = new Engine_UiGuiBoxes();
		AssertThat(boxes.Any).IsFalse();

		boxes.GuestMessageOpened(Box, "Unnamed");
		AssertThat(boxes.Any).IsTrue();
		AssertThat(DemandInPlay(GameUi.BoxKeepsUiDrawn(false, boxes.Any, 0))).IsEqual(UiViewportDemand.Continuous);

		boxes.GuestMessageClosed(Box, "Unnamed");
		AssertThat(boxes.Any).IsFalse();
		AssertThat(DemandInPlay(GameUi.BoxKeepsUiDrawn(false, boxes.Any, 0))).IsEqual(UiViewportDemand.DirtyTracked);
	}

	[TestCase]
	public void AnOpenDisplayBoxKeepsTheUiDrawn()
	{
		AssertThat(Engine_UiDisplayBoxes.Open.Count).IsEqual(0);

		Engine_UiDisplayBoxes.Opened(Box, Engine_UiDisplayBoxes.Message, "Unnamed",
			"New expression learned: Feign Attack", Array.Empty<string>());
		AssertThat(DemandInPlay(GameUi.BoxKeepsUiDrawn(false, false, Engine_UiDisplayBoxes.Open.Count)))
			.IsEqual(UiViewportDemand.Continuous);

		Engine_UiDisplayBoxes.Closed(Box);
		AssertThat(DemandInPlay(GameUi.BoxKeepsUiDrawn(false, false, Engine_UiDisplayBoxes.Open.Count)))
			.IsEqual(UiViewportDemand.DirtyTracked);
	}

	[TestCase]
	public void AnOwnedSurfaceOnScreenKeepsTheUiDrawn()
	{
		AssertThat(GameUi.BoxKeepsUiDrawn(true, false, 0)).IsTrue();
		AssertThat(DemandInPlay(GameUi.BoxKeepsUiDrawn(true, false, 0))).IsEqual(UiViewportDemand.Continuous);
	}

	[TestCase]
	public void TheOverlayRuleAsksTheBoxes()
	{
		string source = RepoSourceHelper.ReadGodotFile("src/Titles/Fable2/game/GameUi.HudRate.cs");
		int rule = source.IndexOf("private bool HasAnyNonHudOverlayVisible(", StringComparison.Ordinal);
		AssertThat(rule).IsGreater(-1);
		int end = source.IndexOf(';', rule);
		AssertThat(end).IsGreater(rule);

		AssertThat(source[rule..end])
			.Contains("BoxKeepsUiDrawn(_surfaces.AnyUp, _boxes.Any, Engine_UiDisplayBoxes.Open.Count)");
	}
}
