using Godot;

namespace Refii.Core;

/// <summary>
/// The window's picture as read back, made ready for a PNG. With HDR 2D on the window holds linear light,
/// whatever the display, and a PNG wants the sRGB curve (values past 1 clip); with it off the values have it already.
/// </summary>
public static class Engine_WindowPicture
{
	/// <summary>
	/// What <see cref="Image.LinearToSrgb"/> takes. An opaque window with HDR 2D reads back as
	/// <see cref="Image.Format.Rgbh"/>, a transparent one as <see cref="Image.Format.Rgbah"/>, Android's as eight bits.
	/// </summary>
	public static bool CanEncode(Image.Format format) =>
		format is Image.Format.Rgb8 or Image.Format.Rgba8 or Image.Format.Rgbh or Image.Format.Rgbah;

	/// <summary>Gives <paramref name="image"/> the sRGB curve when the viewport it was read from holds linear light.</summary>
	public static void ToSrgb(Image image, bool linear)
	{
		if (!linear)
		{
			return;
		}

		if (!CanEncode(image.GetFormat()))
		{
			image.Convert(Image.Format.Rgbah);
		}

		image.LinearToSrgb();
	}
}
