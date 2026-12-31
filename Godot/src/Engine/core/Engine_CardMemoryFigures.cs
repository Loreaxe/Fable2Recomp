using System;
using Refii.Textures;

namespace Refii.Core;

/// <summary>
/// Every number about what the games need of a graphics card, in MiB unless it says otherwise, and for each
/// whether it was measured. The launcher's line and the room for returning textures both take theirs from here:
/// after a run on a card, this is the one place to correct.
/// </summary>
/// <remarks>
/// MEASURED means read from the driver's figure for the whole process: NVIDIA, 8 GB, Linux, 1280x720, after four
/// changes of level. ESTIMATED means worked out from those, at the upper end of the range, so that the line speaks
/// rather than keeps silent.
/// </remarks>
public static class Engine_CardMemoryFigures
{
	/// <summary>One number, and whether a run has shown it.</summary>
	public readonly record struct Figure(int Megabytes, bool Measured)
	{
		public static Figure operator +(Figure a, Figure b) => new(a.Megabytes + b.Megabytes, a.Measured && b.Measured);
	}

	private static Figure Measured(int megabytes) => new(megabytes, true);

	private static Figure Estimated(int megabytes) => new(megabytes, false);

	// ---- Fable 2

	/// <summary>Modern. Medium was expected at 3300 to 3600, Small at 2900 to 3400.</summary>
	private static Figure Fable2Modern(TextureBudgetLevel level) => level switch
	{
		TextureBudgetLevel.Small => Estimated(3400),
		TextureBudgetLevel.Medium => Estimated(3600),
		_ => Measured(3979),
	};

	/// <summary>Classic Emulated, the hidden scene's textures whole. Small was expected at 4000 to 4600.</summary>
	private static Figure Fable2Classic(TextureBudgetLevel level) => level switch
	{
		TextureBudgetLevel.Small => Estimated(4600),
		TextureBudgetLevel.Medium => Estimated(5000),
		_ => Measured(5258),
	};

	/// <summary>What Classic Emulated needs less while those textures rest, at the lower end.</summary>
	private static Figure RestingSaves(TextureBudgetLevel level) => level switch
	{
		TextureBudgetLevel.Small => Estimated(350),
		TextureBudgetLevel.Medium => Estimated(500),
		_ => Estimated(700),
	};

	// ---- Fable 3

	/// <summary>Modern with textures as shipped, in one level only (GypsyCamp).</summary>
	private static readonly Figure Fable3ModernPlain = Measured(1124);

	/// <summary>Classic Emulated with textures as shipped, the highest of those runs.</summary>
	private static readonly Figure Fable3ClassicPlain = Measured(2778);

	/// <summary>
	/// Classic Emulated with enlarged textures: a peak that was reported once, but whose run was not found again,
	/// so not known for which settings it holds.
	/// </summary>
	private static readonly Figure Fable3Classic = Estimated(3695);

	/// <summary>Modern with enlarged textures: the same, less the emulated graphics' share.</summary>
	private static readonly Figure Fable3Modern = Estimated(2700);

	// ---- both

	/// <summary>Path tracing's structures and targets, on top of Modern.</summary>
	private static readonly Figure PathTracing = Estimated(1000);

	/// <summary>The emulated graphics' share of Classic Emulated: 1233 to 1279 in Fable 2, about 1000 in Fable 3.</summary>
	private static readonly Figure EmulatedGraphics = Measured(1279);

	/// <summary>What the desktop and other programs hold of a card.</summary>
	private static readonly Figure Desktop = Estimated(500);

	/// <summary>The bytes of all targets for one pixel of the 3D picture. A count of the formats, not a run.</summary>
	private const int BytesPerScenePixel = 160;

	/// <summary>The same for one pixel of the window: the 2D target and the pictures handed to the screen.</summary>
	private const int BytesPerWindowPixel = 40;

	/// <summary>The size the needs above were measured or estimated at.</summary>
	private const long BasePixels = 1280L * 720;

	/// <summary>What is left free on the card when textures come back: the game itself goes on loading.</summary>
	private const int SpareWhenTexturesReturn = 256;

	/// <summary>
	/// How much of the scene's textures may be whole at a time, all together, where neither the card's size nor
	/// what is free on it can be read. A choice, not a measurement.
	/// </summary>
	public const int RoomWhenUnknown = 512;

	/// <summary>What the desktop and other programs hold of a card.</summary>
	public static int DesktopMegabytes => Desktop.Megabytes;

	/// <summary>What a session needs; see <see cref="Need"/>.</summary>
	/// <param name="Title">The game.</param>
	/// <param name="Classic">The game's own picture, with Godot's scene loaded behind it.</param>
	/// <param name="Rests">That scene's textures rest while it is hidden.</param>
	/// <param name="Traced">Path tracing is on.</param>
	/// <param name="Enlarged">Textures are enlarged (HD Enhanced Textures).</param>
	/// <param name="Level">The size of the world's textures.</param>
	/// <param name="ScenePixels">Pixels the 3D scene is drawn with.</param>
	/// <param name="WindowPixels">Pixels of the window.</param>
	public readonly record struct Session(
		Engine_Title Title, bool Classic, bool Rests, bool Traced, bool Enlarged, TextureBudgetLevel Level,
		long ScenePixels, long WindowPixels);

	/// <summary>What the whole process needs of the card. Pure.</summary>
	public static Figure Need(in Session session)
	{
		Figure need;
		if (session.Title == Engine_Title.Fable3)
		{
			// One number for every texture size: how much a smaller one saves there is not known.
			need = session.Enlarged
				? session.Classic ? Fable3Classic : Fable3Modern
				: session.Classic ? Fable3ClassicPlain : Fable3ModernPlain;
		}
		else
		{
			// Textures as shipped are about what the small size leaves of them.
			TextureBudgetLevel level = session.Enlarged ? session.Level : TextureBudgetLevel.Small;
			need = session.Classic ? Fable2Classic(level) : Fable2Modern(level);
			if (session.Classic && session.Rests)
			{
				Figure less = RestingSaves(level);
				need = new Figure(need.Megabytes - less.Megabytes, need.Measured && less.Measured);
			}
		}

		if (session.Traced)
		{
			need += PathTracing;
		}

		long more = (Math.Max(0L, session.ScenePixels - BasePixels) * BytesPerScenePixel) +
			(Math.Max(0L, session.WindowPixels - BasePixels) * BytesPerWindowPixel);
		return more == 0 ? need : need + Estimated((int)(more >> 20));
	}

	/// <summary>
	/// How much may come back of the hidden scene's textures, in MiB, 0 when the card is full. What the driver
	/// says is free goes first; without it, what a card of this size has left beside the rest of the process.
	/// Null where neither is known: then <see cref="RoomWhenUnknown"/> holds for all of them together. Pure.
	/// </summary>
	/// <param name="freeMegabytes">What the driver says is free, or null.</param>
	/// <param name="cardMegabytes"><see cref="Engine_VideoMemory.Megabytes"/>; 0 is not known.</param>
	/// <param name="godotMegabytes">What Godot itself holds now.</param>
	public static int? Room(int? freeMegabytes, int cardMegabytes, int godotMegabytes) =>
		freeMegabytes is { } free ? Math.Max(0, free - SpareWhenTexturesReturn)
		: cardMegabytes > 0 ? Math.Max(0,
			cardMegabytes - Desktop.Megabytes - EmulatedGraphics.Megabytes - godotMegabytes - SpareWhenTexturesReturn)
		: null;
}
