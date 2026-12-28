using Godot;

namespace Refii.Video;

/// <summary>
/// The caption line over a story film. The guest hands over one line of any length (the Italian ones run
/// past 80 letters); it is laid in rows inside the picture, growing upward from the guest's own foot at
/// 7/8 of the screen height.
/// </summary>
public static class Engine_FilmCaption
{
	/// <summary>The most of the window's width a row takes.</summary>
	public const float WidthShare = 0.86f;

	/// <summary>A row's width in letters' heights, so a wide window does not stretch one row across it.</summary>
	public const float RowEms = 46f;

	/// <summary>The letters' height for a window: 28 of 720 lines.</summary>
	public static int FontSize(Vector2 window) => Mathf.Max(12, Mathf.RoundToInt(window.Y * 28f / 720f));

	/// <summary>The width rows are wrapped at.</summary>
	public static float RowWidth(Vector2 window) => Mathf.Min(window.X * WidthShare, RowEms * FontSize(window));

	/// <summary>The caption's label, hidden until there is a line.</summary>
	public static Label Create()
	{
		var caption = new Label
		{
			Name = "VideoCaption",
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Bottom,
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			AnchorLeft = 0.5f,
			AnchorRight = 0.5f,
			AnchorTop = 0f,
			AnchorBottom = 0.875f,
			GrowHorizontal = Control.GrowDirection.Both,
			GrowVertical = Control.GrowDirection.Begin,
			Visible = false,
		};
		caption.AddThemeColorOverride("font_color", Colors.White);
		caption.AddThemeColorOverride("font_outline_color", Colors.Black);
		return caption;
	}

	/// <summary>Sizes the caption for the window it is drawn in.</summary>
	public static void Lay(Label caption, Vector2 window)
	{
		int size = FontSize(window);
		if (caption.GetThemeFontSize("font_size") != size)
		{
			caption.AddThemeFontSizeOverride("font_size", size);
			caption.AddThemeConstantOverride("outline_size", Mathf.Max(2, size / 8));
		}

		float half = RowWidth(window) * 0.5f;
		caption.OffsetLeft = -half;
		caption.OffsetRight = half;
	}
}
