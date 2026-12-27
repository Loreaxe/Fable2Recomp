using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Refii.Launcher.Pad;

/// <summary>
/// Lets up and down reach the whole of a message box or file dialog. Godot looks for the next control
/// only among those under the same top control, and a dialog's OK and Cancel are not under the one its
/// contents are in: from a text field or the file list no direction led to them.
/// </summary>
public sealed class LauncherPadDialogs
{
	private readonly HashSet<ulong> _known = new();

	/// <summary>Takes care of every dialog that is open in <paramref name="viewport"/> and new.</summary>
	public void Follow(Viewport viewport)
	{
		foreach (Window window in viewport.GetEmbeddedSubwindows())
		{
			if (window is AcceptDialog dialog && _known.Add(dialog.GetInstanceId()))
			{
				dialog.WindowInput += @event => OnInput(dialog, @event);
			}
		}
	}

	private static void OnInput(AcceptDialog dialog, InputEvent @event)
	{
		LauncherPadDirection direction =
			Input.IsActionJustPressedByEvent("ui_down", @event) ? LauncherPadDirection.Down :
			Input.IsActionJustPressedByEvent("ui_up", @event) ? LauncherPadDirection.Up :
			LauncherPadDirection.None;
		if (direction == LauncherPadDirection.None || dialog.GuiGetFocusOwner() is not { } from)
		{
			return;
		}

		// Godot goes first: a list moves through its rows, and only at its end is there nothing left to do.
		int row = Row(from);
		Callable.From(() =>
		{
			if (GodotObject.IsInstanceValid(dialog) && dialog.Visible && dialog.GuiGetFocusOwner() == from &&
				Row(from) == row)
			{
				Move(dialog, from, direction);
			}
		}).CallDeferred();
	}

	private static void Move(AcceptDialog dialog, Control from, LauncherPadDirection direction)
	{
		var candidates = new List<Control>();
		Collect(dialog, candidates);
		candidates.Remove(from);
		int index = LauncherPadNeighbours.Choose(
			LauncherPadScope.Bounds(from), candidates.ConvertAll(LauncherPadScope.Bounds), direction);
		if (index >= 0)
		{
			candidates[index].GrabFocus();
		}
	}

	private static int Row(Control control) =>
		control is ItemList list ? list.GetSelectedItems().FirstOrDefault(-1) : -1;

	private static void Collect(Node node, List<Control> found)
	{
		foreach (Node child in node.GetChildren(includeInternal: true))
		{
			if (child is not Control { Visible: true } control)
			{
				continue;
			}

			if (control.FocusMode == Control.FocusModeEnum.All && control is not (BaseButton { Disabled: true } or ScrollBar))
			{
				found.Add(control);
			}

			Collect(control, found);
		}
	}
}
