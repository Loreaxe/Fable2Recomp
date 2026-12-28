namespace Refii.Tests;

using GdUnit4;
using Godot;
using Refii.Core;
using static GdUnit4.Assertions;

/// <summary>The window's picture as a PNG: the sRGB curve exactly once, whatever format it was read back in.</summary>
[TestSuite]
public class WindowPictureTests
{
	// 0.2140 in linear light is 0.5 with the curve.
	private const float Linear = 0.2140f;

	private static float After(Image.Format format, bool linear)
	{
		using Image image = Image.CreateEmpty(8, 8, false, format);
		image.Fill(new Color(Linear, Linear, Linear));
		Engine_WindowPicture.ToSrgb(image, linear);
		return image.GetPixel(3, 3).G;
	}

	/// <summary>Rgbh is what an opaque window with HDR 2D gives; it was left out once and every shot was too dark.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void LinearLightGetsTheCurveInEveryFormat()
	{
		foreach (Image.Format format in new[]
		{
			Image.Format.Rgbh, Image.Format.Rgbah, Image.Format.Rgb8, Image.Format.Rgba8, Image.Format.Rgbaf, Image.Format.Rgbf,
		})
		{
			AssertThat(After(format, linear: true)).OverrideFailureMessage(format.ToString()).IsBetween(0.49f, 0.51f);
		}
	}

	[TestCase]
	[RequireGodotRuntime]
	public void AWindowWithoutHdr2DIsLeftAlone()
	{
		foreach (Image.Format format in new[] { Image.Format.Rgba8, Image.Format.Rgbah })
		{
			AssertThat(After(format, linear: false)).OverrideFailureMessage(format.ToString()).IsBetween(0.20f, 0.22f);
		}
	}
}
