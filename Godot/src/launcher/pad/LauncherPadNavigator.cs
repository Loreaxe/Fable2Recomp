using System.Collections.Generic;
using System.Linq;
using Godot;
using Refii.Core;

namespace Refii.Launcher.Pad;

/// <summary>
/// Makes the launcher usable with a controller: the D-pad and the left stick move the selection, A
/// presses, B goes back, the shoulder buttons change tabs and the right stick scrolls. The arrow keys
/// and Escape do the same, which is what a Steam Deck's buttons are in its desktop layout.
/// </summary>
/// <remarks>
/// It chooses what is selected and lets Godot's controls do the rest. Menus and message boxes are
/// windows of their own: Godot sends them the controller first, and <see cref="LauncherPadBindings"/>
/// is all they need. The mouse takes over at its first movement and the frame disappears.
/// </remarks>
public partial class LauncherPadNavigator : Node
{
	private const float ScrollSpeed = 1100.0f;
	private const float ScrollStep = 60.0f;
	private const float StickDeadZone = 0.25f;

	/// <summary>Frames without a selection before one is made: rebuilt rows need a frame to find their place.</summary>
	private const int FramesUntilRestore = 2;

	private readonly ILauncherPadHost _host;
	private readonly LauncherPadScope _scope;
	private readonly LauncherPadFrame _frame = new();
	private readonly LauncherPadGate _gate = new();
	private readonly LauncherPadHeld _held = new();
	private readonly LauncherPadDialogs _dialogs = new();
	private readonly Dictionary<ulong, (Control Control, LauncherPadMemory Place)> _left = new();
	private readonly Dictionary<Control, (bool Open, Control? Before)> _drawers = new();

	private Vector2 _stick;
	private float _scroll;
	private bool _inBackground;
	private bool _active;
	private ulong _scopeId;
	private int _framesWithout;

	/// <param name="page">The launcher's root control; this node is added to it.</param>
	/// <param name="host">The launcher.</param>
	public LauncherPadNavigator(Control page, ILauncherPadHost host)
	{
		_host = host;
		_scope = new LauncherPadScope(page, new[] { host.News.Drawer, host.Management.Drawer });
		Name = "PadNavigator";
	}

	/// <inheritdoc />
	public override void _Ready()
	{
		AddChild(_frame);
		LauncherPadBindings.Set(true);
		_drawers[_host.News.Drawer] = (_host.News.Drawer.Visible, null);
		_drawers[_host.Management.Drawer] = (_host.Management.Drawer.Visible, null);
	}

	/// <inheritdoc />
	public override void _ExitTree() => LauncherPadBindings.Set(false);

	/// <inheritdoc />
	public override void _Notification(int what)
	{
		// Told, not asked: Steam's Gaming Mode need not report a window in front at all, and the
		// launcher must not be deaf there. Only a window that was left is in the background.
		if (what == NotificationApplicationFocusOut)
		{
			_inBackground = true;
		}
		else if (what == NotificationApplicationFocusIn)
		{
			_inBackground = false;
		}
	}

	/// <inheritdoc />
	public override void _Input(InputEvent @event)
	{
		bool isPad = @event is InputEventJoypadButton or InputEventJoypadMotion;
		if (isPad && (!_gate.Open || _host.GameHasPad || _inBackground || IsDouble(@event.Device)))
		{
			GetViewport().SetInputAsHandled();
			return;
		}

		if (_host.IsCapturingKey)
		{
			if (isPad)
			{
				if (@event is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.B })
				{
					_host.CancelKeyCapture();
				}

				GetViewport().SetInputAsHandled();
			}

			return;
		}

		switch (@event)
		{
			case InputEventMouseButton or InputEventScreenTouch:
			case InputEventMouseMotion motion when motion.Relative.Length() > 2.0f:
				_active = false;
				_frame.Surround(null);
				break;

			case InputEventJoypadButton button:
				OnButton(button);
				break;

			case InputEventJoypadMotion motion:
				OnStick(motion);
				break;

			case InputEventKey { Pressed: true } key:
				OnKey(key);
				break;
		}
	}

	/// <inheritdoc />
	public override void _Process(double delta)
	{
		_gate.Update(_host.GameHasPad, _inBackground, AnyButtonDown());
		LauncherPadBindings.Set(_gate.Open);
		_dialogs.Follow(GetViewport());
		if (!_gate.Open || HasWindowOnTop())
		{
			_held.Hold(LauncherPadDirection.None);
			_stick = Vector2.Zero;
			_scroll = 0.0f;
			_frame.Surround(null);
			return;
		}

		if (!_active)
		{
			NoteDrawers(follow: false);
			return;
		}

		KeepSelection();
		if (_held.Tick(delta))
		{
			Move(_held.Direction, repeated: true);
		}

		if (_scroll != 0.0f && ScrollArea() is { } area)
		{
			area.ScrollVertical += (int)(_scroll * ScrollSpeed * delta);
		}

		_frame.Surround(Selected());
	}

	private void OnButton(InputEventJoypadButton button)
	{
		LauncherPadDirection direction = LauncherPadHeld.FromButton(button.ButtonIndex);
		if (direction != LauncherPadDirection.None)
		{
			GetViewport().SetInputAsHandled();
			if (button.Pressed)
			{
				Push(direction);
			}
			else if (_held.Direction == direction)
			{
				_held.Hold(LauncherPadDirection.None);
			}

			return;
		}

		switch (button.ButtonIndex)
		{
			case JoyButton.A when button.Pressed:
				// Passed on to the selected control, unless nobody could see which one that is.
				if (WakeUp() || Selected() is null)
				{
					GetViewport().SetInputAsHandled();
				}
				else if (Selected() is LineEdit edit && edit.IsEditing())
				{
					edit.Unedit();
					GetViewport().SetInputAsHandled();
				}

				break;

			case JoyButton.B:
				GetViewport().SetInputAsHandled();
				if (button.Pressed)
				{
					WakeUp();
					GoBack();
				}

				break;

			case JoyButton.LeftShoulder:
			case JoyButton.RightShoulder:
				GetViewport().SetInputAsHandled();
				if (button.Pressed)
				{
					WakeUp();
					ChangeTab(button.ButtonIndex == JoyButton.LeftShoulder ? -1 : 1);
				}

				break;
		}
	}

	private void OnStick(InputEventJoypadMotion motion)
	{
		switch (motion.Axis)
		{
			case JoyAxis.LeftX:
				_stick.X = motion.AxisValue;
				break;
			case JoyAxis.LeftY:
				_stick.Y = motion.AxisValue;
				break;
			case JoyAxis.RightY:
				_scroll = Mathf.Abs(motion.AxisValue) < StickDeadZone ? 0.0f : motion.AxisValue;
				if (_scroll != 0.0f)
				{
					WakeUp();
				}

				GetViewport().SetInputAsHandled();
				return;
			default:
				return;
		}

		GetViewport().SetInputAsHandled();
		LauncherPadDirection before = _held.Direction;
		LauncherPadDirection now = LauncherPadHeld.FromStick(_stick, before);
		if (now != LauncherPadDirection.None)
		{
			Push(now);
		}
		else if (before != LauncherPadDirection.None && !IsDpadDown())
		{
			_held.Hold(LauncherPadDirection.None);
		}
	}

	private void OnKey(InputEventKey key)
	{
		if (key.CtrlPressed || key.AltPressed || key.ShiftPressed || key.MetaPressed)
		{
			return;
		}

		bool typing = GetViewport().GuiGetFocusOwner() switch
		{
			LineEdit edit => edit.IsEditing(),
			TextEdit => true,
			_ => false,
		};
		LauncherPadDirection direction = key.Keycode switch
		{
			Key.Up => LauncherPadDirection.Up,
			Key.Down => LauncherPadDirection.Down,
			Key.Left => LauncherPadDirection.Left,
			Key.Right => LauncherPadDirection.Right,
			_ => LauncherPadDirection.None,
		};
		if (direction != LauncherPadDirection.None && !typing)
		{
			GetViewport().SetInputAsHandled();
			if (!WakeUp())
			{
				Move(direction);
			}
		}
		else if (key.Keycode == Key.Escape && !key.Echo && GoBack())
		{
			GetViewport().SetInputAsHandled();
		}
	}

	private void Push(LauncherPadDirection direction)
	{
		if (_held.Hold(direction) && !WakeUp())
		{
			Move(direction);
		}
	}

	/// <summary>
	/// The first press after the mouse only shows the selection; true when this was that press.
	/// </summary>
	private bool WakeUp()
	{
		if (_active)
		{
			return false;
		}

		_active = true;
		if (Selected() is null)
		{
			Select(FirstControl());
		}

		_scopeId = ScopeId();
		_framesWithout = 0;
		return true;
	}

	/// <summary>The selected control, or null when it is not one that can be seen.</summary>
	private Control? Selected() =>
		GetViewport().GuiGetFocusOwner() is { } owner && _scope.Holds(owner) ? owner : null;

	private void Select(Control? control)
	{
		if (control is null)
		{
			return;
		}

		control.GrabFocus();

		// Selecting a text field is not yet typing in it: that would swallow the next directions.
		if (control is LineEdit edit && edit.IsEditing())
		{
			edit.Unedit();
		}

		for (ScrollContainer? area = LauncherPadScope.ScrollAround(control);
			area is not null;
			area = LauncherPadScope.ScrollAround(area))
		{
			area.EnsureControlVisible(control);
		}
	}

	private void Move(LauncherPadDirection direction, bool repeated = false)
	{
		if (Selected() is not { } from)
		{
			Select(FirstControl());
			return;
		}

		if (from is LineEdit edit && edit.IsEditing())
		{
			edit.Unedit();
		}

		if (LauncherPadAdjust.Try(from, direction))
		{
			return;
		}

		bool vertical = direction is LauncherPadDirection.Up or LauncherPadDirection.Down;
		bool atEnd = !vertical && from is Slider;
		if (atEnd && repeated)
		{
			return;
		}

		List<Control> all = _scope.Candidates();
		all.Remove(from);
		ScrollContainer? area = LauncherPadScope.ScrollAround(from);

		// Within a scrolling list first: its next row is often outside the visible part, behind what
		// stands under the list.
		List<Control> listed = area is null ? new List<Control>() : all.Where(area.IsAncestorOf).ToList();
		if (vertical)
		{
			listed = LauncherPadNeighbours.NextRow(
				LauncherPadScope.Bounds(from), listed.ConvertAll(LauncherPadScope.Bounds), direction)
				.ConvertAll(index => listed[index]);
		}

		// Up and down stay in the drawer: past its last row the selection would jump to a card beside it.
		Control? drawer = vertical ? DrawerAround(from) : null;
		Control? next = Nearest(from, listed, direction, straightOnly: !vertical);

		// A slider at its end leads to the reset button beside it, and nowhere else: one push too many
		// must not leave the settings.
		next ??= atEnd ? null : Nearest(
			from,
			all.Where(control => (area is null || !area.IsAncestorOf(control)) &&
				(drawer is null || drawer.IsAncestorOf(control)) &&
				LauncherPadScope.IsScrolledIntoView(control)).ToList(),
			direction,
			straightOnly: false);
		if (vertical && next is not null && LauncherPadScope.ScrollAround(next) is { } entered && entered != area)
		{
			// Into a list from above or below: the start of the row, not the delete button at its end.
			List<Control> rows = all.Where(entered.IsAncestorOf).ToList();
			next = LauncherPadNeighbours.NextRow(
				LauncherPadScope.Bounds(from), rows.ConvertAll(LauncherPadScope.Bounds), direction)
				.ConvertAll(index => rows[index])
				.MinBy(control => LauncherPadScope.Bounds(control).Position.X) ?? next;
		}

		if (next is not null)
		{
			Select(next);
		}
		else if (vertical && ScrollArea() is { } text)
		{
			text.ScrollVertical += (int)(direction == LauncherPadDirection.Up ? -ScrollStep : ScrollStep);
		}
	}

	private static Control? Nearest(
		Control from, List<Control> candidates, LauncherPadDirection direction, bool straightOnly)
	{
		int index = LauncherPadNeighbours.Choose(
			LauncherPadScope.Bounds(from),
			candidates.ConvertAll(LauncherPadScope.Bounds),
			direction,
			straightOnly);
		return index < 0 ? null : candidates[index];
	}

	/// <summary>Closes what is on top. False when there was nothing to close.</summary>
	private bool GoBack()
	{
		if (GetViewport().GuiGetFocusOwner() is LineEdit edit && edit.IsEditing())
		{
			edit.Unedit();
			return true;
		}

		if (_scope.Dialog() is { } dialog)
		{
			// What every dialog's own Cancel or Close does.
			dialog.QueueFree();
			return true;
		}

		if (DrawerInUse() is { } drawer)
		{
			_host.CloseDrawer(drawer.Drawer);
			return true;
		}

		return false;
	}

	private void ChangeTab(int step)
	{
		if (_scope.Dialog() is null && DrawerInUse() is { } drawer &&
			LauncherPadAdjust.SelectTab(drawer.Tabs, drawer.Tabs.CurrentTab + step))
		{
			Select(drawer.Tabs);
		}
	}

	/// <summary>The open drawer the selection is in, else the one that is open.</summary>
	private (Control Drawer, TabBar Tabs)? DrawerInUse()
	{
		Control? selected = Selected();
		(Control Drawer, TabBar Tabs)[] open = new[] { _host.Management, _host.News }
			.Where(drawer => drawer.Drawer.Visible)
			.ToArray();
		foreach ((Control Drawer, TabBar Tabs) drawer in open)
		{
			if (selected is not null && drawer.Drawer.IsAncestorOf(selected))
			{
				return drawer;
			}
		}

		return open.Length == 0 ? null : open[0];
	}

	/// <summary>The drawer <paramref name="control"/> is in, or null.</summary>
	private Control? DrawerAround(Control control) =>
		new[] { _host.Management.Drawer, _host.News.Drawer }.FirstOrDefault(drawer => drawer.IsAncestorOf(control));

	/// <summary>Follows dialogs and drawers that open and close, and rows that were rebuilt.</summary>
	private void KeepSelection()
	{
		NoteDrawers(follow: true);

		ulong scope = ScopeId();
		if (scope != _scopeId)
		{
			_scopeId = scope;
			_framesWithout = 0;
			if (_left.TryGetValue(scope, out (Control Control, LauncherPadMemory Place) left))
			{
				Restore(left.Control, left.Place);
			}
			else
			{
				Select(FirstControl());
			}

			return;
		}

		if (Selected() is { } selected)
		{
			_left[scope] = (selected, Remember(selected));
			_framesWithout = 0;
		}
		else if (++_framesWithout >= FramesUntilRestore)
		{
			_framesWithout = 0;
			if (_left.TryGetValue(scope, out (Control Control, LauncherPadMemory Place) left))
			{
				Restore(left.Control, left.Place);
			}
			else
			{
				Select(FirstControl());
			}
		}
	}

	private void Restore(Control control, LauncherPadMemory place)
	{
		if (_scope.Holds(control))
		{
			Select(control);
			return;
		}

		List<Control> candidates = _scope.Candidates();
		int index = place.Find(candidates.ConvertAll(Remember));
		Select(index < 0 ? null : candidates[index]);
	}

	private static LauncherPadMemory Remember(Control control) => new(
		LauncherPadScope.Bounds(control), control.GetClass(), control is Button button ? button.Text : string.Empty);

	/// <summary>
	/// A drawer that opened takes the selection, and one that closed gives it back to where it was.
	/// </summary>
	private void NoteDrawers(bool follow)
	{
		foreach ((Control drawer, TabBar tabs) in new[] { _host.News, _host.Management })
		{
			(bool wasOpen, Control? before) = _drawers[drawer];
			if (drawer.Visible == wasOpen)
			{
				continue;
			}

			if (drawer.Visible)
			{
				_drawers[drawer] = (true, GetViewport().GuiGetFocusOwner());
				if (follow && _scope.Dialog() is null)
				{
					Select(tabs);
				}

				continue;
			}

			_drawers[drawer] = (false, null);
			if (follow && Selected() is null)
			{
				Select(_scope.Holds(before) ? before : FirstControl());
			}
		}
	}

	/// <summary>What to select where nothing has been yet: Play, or a dialog's first control.</summary>
	private Control? FirstControl()
	{
		if (_scope.Dialog() is null && _host.StartControl is { } start && _scope.Holds(start))
		{
			return start;
		}

		List<Control> candidates = _scope.Candidates();
		return candidates.Find(control => control is not LineEdit) ?? candidates.FirstOrDefault();
	}

	private ulong ScopeId() => _scope.Dialog()?.GetInstanceId() ?? 0;

	/// <summary>The scrolling area around the selection, else the largest one of what it is in.</summary>
	private ScrollContainer? ScrollArea()
	{
		if (Selected() is { } selected && LauncherPadScope.ScrollAround(selected) is { } around)
		{
			return around;
		}

		Control? root = _scope.Dialog() ?? DrawerInUse()?.Drawer;
		return root?.FindChildren("*", nameof(ScrollContainer), recursive: true, owned: false)
			.OfType<ScrollContainer>()
			.Where(area => area.IsVisibleInTree())
			.OrderByDescending(area => area.Size.Y)
			.FirstOrDefault();
	}

	/// <summary>Whether a menu or a message box is open. Godot gives those the controller itself.</summary>
	private bool HasWindowOnTop() =>
		GetViewport().GetEmbeddedSubwindows().Any(window => window.Visible && window.HasFocus());

	/// <summary>Whether another controller already sends the same (<see cref="Engine_SteamDeckPad"/>).</summary>
	private static bool IsDouble(int device) =>
		Engine_SteamDeckPad.SetHere && Input.GetConnectedJoypads().Contains(device) &&
		!Engine_Joypads.Connected().Contains(device);

	private static bool IsDpadDown() => IsAnyDown(
		JoyButton.DpadUp, JoyButton.DpadDown, JoyButton.DpadLeft, JoyButton.DpadRight);

	private static bool AnyButtonDown() => IsDpadDown() || IsAnyDown(JoyButton.A, JoyButton.B);

	private static bool IsAnyDown(params JoyButton[] buttons) => Input.GetConnectedJoypads()
		.Any(pad => buttons.Any(button => Input.IsJoyButtonPressed(pad, button)));
}
