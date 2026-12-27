using System;
using Godot;

namespace Refii.Launcher.Pad;

/// <summary>What a direction does inside the selected control, before it moves the selection.</summary>
public static class LauncherPadAdjust
{
	/// <summary>
	/// Moves a slider, a number field, a row of tabs or a list one step. False when the control does
	/// nothing with that direction or is at its end, so that the selection moves on.
	/// </summary>
	public static bool Try(Control control, LauncherPadDirection direction)
	{
		int across = direction switch
		{
			LauncherPadDirection.Left => -1,
			LauncherPadDirection.Right => 1,
			_ => 0,
		};
		int down = direction switch
		{
			LauncherPadDirection.Up => -1,
			LauncherPadDirection.Down => 1,
			_ => 0,
		};

		switch (control)
		{
			case Slider { Editable: true } slider when across != 0:
				double before = slider.Value;
				slider.Value += across * SliderStep(slider.MinValue, slider.MaxValue, slider.Step);
				return slider.Value != before;

			case LineEdit when across != 0 && control.GetParent() is SpinBox { Editable: true } spin:
				spin.Value += across * spin.Step;
				return true;

			case TabBar tabs when across != 0:
				return SelectTab(tabs, tabs.CurrentTab + across);

			case ItemList list when down != 0:
				int[] selected = list.GetSelectedItems();
				int next = selected.Length == 0 ? (down > 0 ? 0 : -1) : selected[0] + down;
				if (next < 0 || next >= list.ItemCount)
				{
					return false;
				}

				// Select() raises no signal, and the page follows the signal.
				list.Select(next);
				list.EnsureCurrentIsVisible();
				list.EmitSignal(ItemList.SignalName.ItemSelected, next);
				return true;

			default:
				return false;
		}
	}

	/// <summary>Shows tab <paramref name="index"/>; false when there is none.</summary>
	public static bool SelectTab(TabBar tabs, int index)
	{
		if (index < 0 || index >= tabs.TabCount)
		{
			return false;
		}

		tabs.CurrentTab = index;
		return true;
	}

	/// <summary>
	/// How far one push moves a slider: its own step, or for a fine one the fortieth of the way that is
	/// a whole number of steps, so that no slider takes hundreds of pushes.
	/// </summary>
	public static double SliderStep(double min, double max, double step)
	{
		double fortieth = (max - min) / 40.0;
		if (step <= 0.0)
		{
			return fortieth;
		}

		return Math.Max(1.0, Math.Round(fortieth / step)) * step;
	}
}
