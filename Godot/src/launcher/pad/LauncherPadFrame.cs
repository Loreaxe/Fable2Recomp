using Godot;
using Refii.Launcher.Core;

namespace Refii.Launcher.Pad;

/// <summary>
/// The gold frame around the selected control. Drawn only while a controller or the arrow keys are in
/// use: many of the launcher's buttons look the same selected as they do under the mouse. A dark line
/// around the gold keeps it visible on the pale panels.
/// </summary>
public partial class LauncherPadFrame : Panel
{
	private const float Gap = 5.0f;
	private const int Line = 2;

	/// <inheritdoc />
	public override void _Ready()
	{
		Name = "PadFrame";
		Visible = false;
		MouseFilter = MouseFilterEnum.Ignore;
		FocusMode = FocusModeEnum.None;
		TopLevel = true;
		ZIndex = 4000;

		AddThemeStyleboxOverride("panel", Ring(new Color(0.13f, 0.08f, 0.03f), Line, LauncherTokens.RadiusSm + 4));

		var gold = new Panel { MouseFilter = MouseFilterEnum.Ignore };
		gold.AddThemeStyleboxOverride("panel", Ring(LauncherTokens.GoldBright, 3, LauncherTokens.RadiusSm + 2));
		AddChild(gold);
		gold.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, Line);
	}

	private static StyleBoxFlat Ring(Color colour, int width, int radius)
	{
		var ring = new StyleBoxFlat { BorderColor = colour, DrawCenter = false };
		ring.SetBorderWidthAll(width);
		ring.SetCornerRadiusAll(radius);
		return ring;
	}

	/// <summary>Puts the frame around <paramref name="control"/>, or hides it for null.</summary>
	public void Surround(Control? control)
	{
		Visible = control is not null;
		if (control is null)
		{
			return;
		}

		Rect2 around = LauncherPadScope.Bounds(control).Grow(Gap);
		Position = around.Position;
		Size = around.Size;
	}
}
