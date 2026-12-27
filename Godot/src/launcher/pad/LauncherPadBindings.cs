using System;
using Godot;

namespace Refii.Launcher.Pad;

/// <summary>
/// The controller buttons Godot's own menus and dialogs react to: A accepts, B closes. Godot binds
/// neither by default (only the D-pad and the left stick, for moving).
/// </summary>
/// <remarks>
/// ADDED AT RUN TIME, NEVER IN <c>project.godot</c>. The game is a second process on the same project,
/// so a binding stored there would reach the game's own controls and every mod. The game's process
/// returns from <c>LauncherApp._Ready</c> before this is ever called.
/// </remarks>
public static class LauncherPadBindings
{
	private static readonly (string Action, JoyButton Button)[] Bindings =
	{
		("ui_accept", JoyButton.A),
		("ui_text_submit", JoyButton.A),
		("ui_cancel", JoyButton.B),
		("ui_close_dialog", JoyButton.B),
	};

	private static InputEventJoypadButton[]? _events;

	/// <summary>Adds the bindings, or takes away the ones added here. Setting the same state twice does nothing.</summary>
	public static void Set(bool enabled)
	{
		if (enabled == _events is not null)
		{
			return;
		}

		if (enabled)
		{
			_events = Array.ConvertAll(Bindings, binding =>
				new InputEventJoypadButton { ButtonIndex = binding.Button, Device = -1 });
			for (int i = 0; i < Bindings.Length; i++)
			{
				InputMap.ActionAddEvent(Bindings[i].Action, _events[i]);
			}

			return;
		}

		for (int i = 0; i < Bindings.Length; i++)
		{
			InputMap.ActionEraseEvent(Bindings[i].Action, _events![i]);
		}

		_events = null;
	}
}
