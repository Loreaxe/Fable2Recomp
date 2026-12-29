namespace Refii.Titles.Fable3;

using Godot;
using Refii.Ui;

/// <summary>
/// The picture <see cref="Fable3MapHold"/> puts in the black's place: the frame the M key was pressed in,
/// read back once and drawn by the screen fade (<see cref="Engine_UiScreenFade.Picture"/>). A frame that
/// does not read back leaves the guest's black.
/// </summary>
public sealed partial class Fable3MapCurtain : Node
{
	private static Fable3MapCurtain? _standing;

	private readonly Fable3MapHold _hold = new();
	private Texture2D? _picture;
	private int _asked;

	private static double Now => Time.GetTicksUsec() / 1_000_000.0;

	public override void _EnterTree() => _standing = this;

	public override void _ExitTree()
	{
		if (_standing == this)
		{
			_standing = null;
		}

		Forget();
	}

	/// <summary>The world map key was pressed in play and its action posted.</summary>
	public static void KeyPressed() => _standing?.Ask();

	/// <summary>The guest called GUI.ToggleWorldMap.</summary>
	public static void MapToggled() => _standing?._hold.Opened();

	private async void Ask()
	{
		if (Fable3MapTable.Presented || Refii.Core.Engine_RdHealth.IsDeviceLost || !_hold.Ask(Now))
		{
			return;
		}

		Forget();
		int asked = _asked;
		await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
		if (asked != _asked || !IsInstanceValid(this) || !IsInsideTree() || !_hold.Active)
		{
			return;
		}

		_picture = Engine_UiLoadingStill.ReadBack(GetViewport());
		if (_picture is null)
		{
			GD.Print("[map-table] the frame before the map did not read back: the guest's own black stands");
		}
	}

	/// <summary>One frame, after the fade was read (<see cref="Engine_UiScreenFade.Drive"/>).</summary>
	public void Drive(Engine_UiScreenFade fade)
	{
		if (!_hold.Active && _picture is null)
		{
			return;
		}

		float alpha = _hold.Step(Now, fade.Alpha, _picture is not null, Fable3MapTable.Presented, Fable3MapTable.Whole);
		fade.Picture(alpha > 0f ? _picture : null, alpha);
		if (!_hold.Active)
		{
			Forget();
		}
	}

	private void Forget()
	{
		++_asked;
		_picture?.Dispose();
		_picture = null;
	}
}
