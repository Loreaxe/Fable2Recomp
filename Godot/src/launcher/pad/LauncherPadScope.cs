using System.Collections.Generic;
using Godot;

namespace Refii.Launcher.Pad;

/// <summary>
/// The controls a controller can reach now: those of the dialog on top, or without one everything on
/// the page that is not under an open drawer.
/// </summary>
public sealed class LauncherPadScope
{
	private readonly Control _page;
	private readonly IReadOnlyList<Control> _drawers;
	private readonly HashSet<ulong> _pageParts = new();

	/// <param name="page">The launcher's root control, before any dialog was opened on it.</param>
	/// <param name="drawers">The panels that slide over the page.</param>
	public LauncherPadScope(Control page, IReadOnlyList<Control> drawers)
	{
		_page = page;
		_drawers = drawers;
		foreach (Node part in page.GetChildren())
		{
			_pageParts.Add(part.GetInstanceId());
		}
	}

	/// <summary>
	/// The dialog on top, or null. A dialog is a control added over the page: the launcher adds its own
	/// to the page, the settings add theirs to the window.
	/// </summary>
	public Control? Dialog()
	{
		return LastDialog(_page.GetWindow()) ?? LastDialog(_page);
	}

	/// <summary>Whether <paramref name="control"/> can stay selected, also when it is switched off for now.</summary>
	public bool Holds(Control? control) =>
		control is not null &&
		GodotObject.IsInstanceValid(control) &&
		control.IsInsideTree() &&
		control.IsVisibleInTree() &&
		(Dialog() is { } dialog ? dialog.IsAncestorOf(control) : _page.IsAncestorOf(control) && !IsCovered(control));

	/// <summary>Everything that can be selected, in the order of the page.</summary>
	public List<Control> Candidates() => Candidates(Dialog() ?? _page);

	/// <summary>Everything in <paramref name="root"/> that can be selected.</summary>
	public List<Control> Candidates(Control root)
	{
		var found = new List<Control>();
		Collect(root, found);
		return found;
	}

	/// <summary>The scrolling area <paramref name="control"/> is in, or null.</summary>
	public static ScrollContainer? ScrollAround(Control control)
	{
		for (Node? node = control.GetParent(); node is not null; node = node.GetParent())
		{
			if (node is ScrollContainer scroll)
			{
				return scroll;
			}
		}

		return null;
	}

	/// <summary>Whether any of <paramref name="control"/> shows inside the scrolling area around it.</summary>
	public static bool IsScrolledIntoView(Control control) =>
		ScrollAround(control) is not { } scroll || scroll.GetGlobalRect().Intersects(control.GetGlobalRect());

	/// <summary>The control's rectangle; a number field's typing area stands for the whole field.</summary>
	public static Rect2 Bounds(Control control) =>
		control is LineEdit && control.GetParent() is SpinBox spin ? spin.GetGlobalRect() : control.GetGlobalRect();

	private Control? LastDialog(Node parent)
	{
		for (int i = parent.GetChildCount() - 1; i >= 0; i--)
		{
			if (parent.GetChild(i) is Control { Visible: true } control &&
				control != _page &&
				control is not LauncherPadFrame &&
				!control.IsQueuedForDeletion() &&
				!_pageParts.Contains(control.GetInstanceId()) &&
				Candidates(control).Count != 0)
			{
				return control;
			}
		}

		return null;
	}

	private void Collect(Node node, List<Control> found)
	{
		// Internal children too: the typing area of a number field is one.
		foreach (Node child in node.GetChildren(includeInternal: true))
		{
			if (child is Window || child.IsQueuedForDeletion())
			{
				continue;
			}

			if (child is Control control)
			{
				if (!control.Visible)
				{
					continue;
				}

				if (CanSelect(control) && !IsCovered(control))
				{
					found.Add(control);
				}
			}

			Collect(child, found);
		}
	}

	private static bool CanSelect(Control control)
	{
		if (control is BaseButton { Disabled: true } or ScrollBar or RichTextLabel or ScrollContainer ||
			control.Size.X < 1.0f || control.Size.Y < 1.0f)
		{
			return false;
		}

		// Godot lets a menu button be selected only with a screen reader running.
		if (control is MenuButton)
		{
			control.FocusMode = Control.FocusModeEnum.All;
		}

		return control.FocusMode == Control.FocusModeEnum.All;
	}

	private bool IsCovered(Control control)
	{
		Vector2 centre = control.GetGlobalRect().GetCenter();
		foreach (Control drawer in _drawers)
		{
			if (!drawer.Visible)
			{
				continue;
			}

			if (drawer.IsAncestorOf(control))
			{
				return false;
			}

			if (_page.IsAncestorOf(control) && IsPagePart(control) && drawer.GetGlobalRect().HasPoint(centre))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>Whether it is part of the page itself, which drawers cover, and not of a dialog, which covers them.</summary>
	private bool IsPagePart(Control control)
	{
		Node node = control;
		while (node.GetParent() is { } parent && parent != _page)
		{
			node = parent;
		}

		return _pageParts.Contains(node.GetInstanceId());
	}
}
