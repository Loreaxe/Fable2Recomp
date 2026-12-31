using System;
using System.Collections.Generic;
using System.IO;
using Refii.Core;

namespace Refii.ClassicWindow;

/// <summary>
/// When the window shows the picture the game draws itself (its own renderer, run by the SDK's graphics driver)
/// instead of Godot's 3D scene. The rules only; <see cref="Refii.Game.GameClassicWindow"/> applies them.
/// Not the Classic Godot renderer, which is Godot drawing with the game's translated shaders.
/// </summary>
public sealed class Engine_ClassicWindow
{
	/// <summary>refii.toml: show the game's own picture (the launcher's Classic look). Off by default.</summary>
	public const string Key = "classic_window";

	/// <summary>
	/// The runtime's setting for the graphics driver the game draws through. Without the classic window it draws
	/// nothing, unless the title's config names one.
	/// </summary>
	public const string DriverKey = "gpu.driver";

	/// <summary>The driver this system has: Direct3D 12 on Windows, Vulkan elsewhere.</summary>
	public const string AnyDriver = "any";

	/// <summary>The same choice under its name of before, which the runtime takes for <see cref="AnyDriver"/>.</summary>
	public const string OldPluginKey = "gpu_plugin";

	/// <summary>The driver's library, by system.</summary>
	private static readonly string[] DriverLibraries = { "rexgpu-xenos-vulkan", "rexgpu-xenos-d3d12" };

	/// <summary>The games that can show their own picture.</summary>
	private static readonly Engine_Title[] Titles = { Engine_Title.Fable2, Engine_Title.Fable3 };

	/// <summary>Without a new picture for this long, Godot's drawing comes back: the driver or its device has stopped.</summary>
	public const double StaleSeconds = 2.0;

	/// <summary>
	/// The longest the last picture stays while the driver still ends frames but holds them all back, because a
	/// pipeline of theirs is being compiled. Meanwhile Godot's own scene must not come up: it is not the look the
	/// player chose, and on a small card all its resting textures would come back for it. With an empty cache the
	/// first level took 25 s of compiling on a fast processor, and a slow one takes several times that. After this
	/// Godot draws: such a pipeline will not come any more. The player's seconds, see <see cref="LongestWaitStep"/>.
	/// </summary>
	public const double CompilingSeconds = 180.0;

	/// <summary>
	/// The longest the load screen waits, once the level is built, for the game to draw it. The game loads the
	/// meshes round the camera first, which took 10 to 12 s; after this the window shows what there is.
	/// </summary>
	public const double CoverSeconds = 20.0;

	/// <summary>
	/// The longest the load screen waits while the driver still compiles pipelines, which <see cref="CoverSeconds"/>
	/// does not count: as long as the last picture would stay, and for the same reason.
	/// </summary>
	public const double CoverCompilingSeconds = CompilingSeconds;

	/// <summary>
	/// Behind the load screen and for the line about shaders the driver counts as compiling for this long after a
	/// frame it held back, as it does for the last picture: a slow computer ends less than a frame a second then.
	/// </summary>
	public const double CompilingLingerSeconds = StaleSeconds;

	/// <summary>
	/// The load screen comes down at a picture the game ends while it loads nothing, but not before this many of
	/// the level. The first ones say nothing: they are black, and the game may only begin to load the meshes round
	/// the camera after them, up to 24 pictures in. About a second.
	/// </summary>
	public const int CoverPictures = 30;

	/// <summary>
	/// The player is told that shaders are being prepared once the game ended no frame for this long while the
	/// driver still has some to create. With the graphics card's own cache filled, all of them take under a second.
	/// </summary>
	public const double PreparingSeconds = 1.0;

	/// <summary>
	/// The same is said once the player has looked at one kept picture, or at the load screen, for this long while
	/// the driver compiles. The game goes on ending frames then, so <see cref="PreparingSeconds"/> never comes.
	/// </summary>
	public const double KeptSeconds = 3.0;

	/// <summary>
	/// How long the line about shaders stays after the wait it was for. Longer than <see cref="KeptSeconds"/>, so
	/// where single pictures come through between two waits the line stands still instead of going and coming. By
	/// the longest step a frame counts, as the next wait is only seen at the first frame past its time.
	/// </summary>
	public const double LineSeconds = KeptSeconds + LongestWaitStep;

	/// <summary>
	/// The line "Preparing shaders 120 / 312": how many are ready and of how many, or null for no line. 0 of 0 is
	/// the line without numbers: what the driver compiles for the first time it has not counted. Pure.
	/// </summary>
	/// <param name="stored">The pipelines the driver creates in the background at the start.</param>
	/// <param name="pending">Those of them still to come.</param>
	/// <param name="sinceFrame">Seconds since the game last ended a frame, while it was not held.</param>
	/// <param name="filmUp">A film covers the window: there is something to see.</param>
	/// <param name="kept"><see cref="WaitsForShaders"/>.</param>
	public static (uint Ready, uint All)? Preparing(uint stored, uint pending, double sinceFrame, bool filmUp, bool kept)
	{
		bool counted = pending != 0 && pending <= stored;
		if (filmUp || (!kept && !(counted && sinceFrame >= PreparingSeconds)))
		{
			return null;
		}
		return counted ? (stored - pending, stored) : (0u, 0u);
	}

	/// <summary>
	/// The most one frame counts where silence is judged: while Godot itself hangs for seconds, nobody looked for a
	/// picture.
	/// </summary>
	public const double LongestStep = 0.1;

	/// <summary>
	/// The same for how long the player waits: <see cref="KeptSeconds"/>, <see cref="LineSeconds"/> and
	/// <see cref="CompilingSeconds"/>. Longer, as a processor busy with shaders may leave Godot only a few frames a
	/// second, and the player waits in real time. A PC that slept for an hour still counts as one second.
	/// </summary>
	public const double LongestWaitStep = 1.0;

	/// <summary>How long after a box closed the rule for one still holds: the game first has to draw its scene again.</summary>
	public const double BoxLingerSeconds = 1.0;

	/// <summary>Under a box, a picture darker than this share of the last one before it is not shown.</summary>
	public const double BoxDarkest = 0.9;

	/// <summary>
	/// The mean of a picture's colours (R8 G8 B8 X8), 0 to 255, from one pixel in 61. Pure.
	/// </summary>
	public static double Brightness(ReadOnlySpan<byte> pixels)
	{
		long sum = 0;
		int looked = 0;
		for (int at = 0; at + 3 < pixels.Length; at += 4 * 61)
		{
			sum += pixels[at] + pixels[at + 1] + pixels[at + 2];
			looked += 3;
		}
		return looked == 0 ? 0.0 : (double)sum / looked;
	}

	/// <summary>
	/// Whether a picture is passed over for the last one. Under a box that stops the game (a tutorial, a question)
	/// the game does not draw its scene, but darkens what is left of its last picture again with every frame, to
	/// black in half a second. A box under which the game goes on keeps its brightness, and its pictures. Pure.
	/// </summary>
	public static bool PassesOver(bool boxUp, double brightness, double beforeTheBox) =>
		boxUp && brightness < beforeTheBox * BoxDarkest;

	/// <summary>Whether <paramref name="title"/> can show its own picture. Pure.</summary>
	public static bool Supports(Engine_Title title) => Array.IndexOf(Titles, title) >= 0;

	/// <summary>Whether this session has a classic window at all. Pure.</summary>
	public static bool Enabled(bool setting, Engine_Title title) => setting && Supports(title);

	/// <summary>
	/// Whether the notice can be read now. Fable 3's title screen is a level of its own, without a hero, and what is
	/// posted there or under a load screen runs out unseen. Pure.
	/// </summary>
	public static bool TellsNow(bool levelUp, bool loadScreenUp, bool heroStands) => levelUp && !loadScreenUp && heroStands;

	/// <summary>
	/// The words for a player whose Classic did not start: the graphics card cannot show it, or the driver did
	/// not load. Pure.
	/// </summary>
	public static string NotStartedKey(bool cardRefused) =>
		cardRefused ? "REFII_CLASSIC_NOT_ON_THIS_CARD" : "REFII_CLASSIC_NOT_STARTED";

	/// <summary>
	/// What the guest is started with besides its own arguments: a graphics driver, unless the config names one
	/// itself (an argument would win over it). A config that says "none" does not: the player chose this look. Pure.
	/// </summary>
	public static string[] GuestArguments(bool enabled, string? configuredDriver) =>
		enabled && (configuredDriver ?? string.Empty).Trim().Trim('"', '\'').Trim() is ("" or "none")
			? new[] { $"--{DriverKey}={AnyDriver}" }
			: Array.Empty<string>();

	private const string CacheScope = "gpu.xenos.";

	/// <summary>The driver's own limits for its texture cache, in MB: the setting, what it is without us, and what a small card gets.</summary>
	private static readonly (string Name, string Usual, int Small)[] CacheLimits =
	{
		("texture_cache_memory_limit_soft", "384", 256),
		("texture_cache_memory_limit_hard", "768", 512),
	};

	/// <summary>
	/// The driver's texture cache on a small card: above the soft limit it drops what was not used for a while,
	/// above the hard one what was used longest ago, never what is in use, and reads it again when needed. So
	/// the picture is the same. Nothing where the card is larger or not known, nor where the player set one of
	/// the limits, in the config or in the environment: an argument would win over both. Pure.
	/// </summary>
	/// <remarks>
	/// Our config files hold the limits under their short names of before, at the driver's usual values: the
	/// launcher writes them, not the player. The runtime still carries those names over
	/// (src/runtime/src/core/old_settings.cpp), so any other value there is the player's own and counts.
	/// </remarks>
	/// <param name="config">The title's config by the runtime's full names (<see cref="Engine_GuestSettings"/>).</param>
	/// <param name="environment">Reads an environment variable; null where there is none.</param>
	/// <param name="cardMegabytes"><see cref="Engine_VideoMemory.Megabytes"/>; 0 is not known.</param>
	public static string[] CacheArguments(
		IReadOnlyDictionary<string, string> config, Func<string, string?> environment, int cardMegabytes)
	{
		if (cardMegabytes is <= 0 or > Refii.Textures.Engine_TextureBudget.SmallCardMegabytes)
		{
			return Array.Empty<string>();
		}
		foreach ((string name, string usual, _) in CacheLimits)
		{
			string full = CacheScope + name;
			if (config.ContainsKey(full) || config.ContainsKey("xenos." + name) || // the SDK's own older name
				(config.TryGetValue(name, out string? old) && old != usual) ||
				!string.IsNullOrEmpty(environment(Engine_GuestSettings.EnvironmentName(full))))
			{
				return Array.Empty<string>();
			}
		}
		return Array.ConvertAll(CacheLimits, limit => $"--{CacheScope}{limit.Name}={limit.Small}");
	}

	/// <summary>
	/// Whether the launcher offers the Classic look: the driver is in <paramref name="directory"/>, where the
	/// runtime library is, and this is a system on which it was tried. Only Linux so far.
	/// </summary>
	public static bool Offered(string directory) => OperatingSystem.IsLinux() && HasDriver(directory);

	/// <summary>Whether <paramref name="directory"/> holds a graphics driver, in any build configuration.</summary>
	public static bool HasDriver(string directory)
	{
		if (directory.Length == 0)
		{
			return false;
		}
		foreach (string library in DriverLibraries)
		{
			foreach (string configuration in new[] { "", "rd", "d" })
			{
				string name = library + configuration;
				if (File.Exists(Path.Combine(directory, $"lib{name}.so")) ||
					File.Exists(Path.Combine(directory, $"{name}.dll")) ||
					File.Exists(Path.Combine(directory, $"lib{name}.dylib")))
				{
					return true;
				}
			}
		}
		return false;
	}

	/// <summary>
	/// Whether the game's own picture already holds a world icon (a sign, a name, a heart, an emotion choice), so
	/// that Godot's would be a second one. An icon on an element of the HUD is in no picture of the game: its HUD
	/// has no scene here, and Godot draws all of it. Pure.
	/// </summary>
	public static bool GameDrawsIcon(bool pictureShown, bool onHudElement) => pictureShown && !onHudElement;

	/// <summary>
	/// The angle of view, in degrees, that Godot's camera needs across the window's width so that what it projects
	/// (markers, names, targets) lies on the picture, in a window narrower than the picture. Null where the window
	/// is as wide or wider: there the picture is as high as the window, and the angle over the height is right as
	/// it is. Pure.
	/// </summary>
	public static float? HorizontalFov(float verticalFov, float windowAspect, float pictureAspect)
	{
		if (!(windowAspect > 0f) || !float.IsFinite(pictureAspect) || windowAspect >= pictureAspect - 0.001f ||
			!(verticalFov > 0f) || verticalFov >= 180f)
		{
			return null;
		}
		double half = Math.Tan(verticalFov * Math.PI / 360.0) * pictureAspect;
		return (float)(Math.Atan(half) * 360.0 / Math.PI);
	}

	/// <summary>What a frame knows.</summary>
	/// <param name="HasWorld">A level is up; the front end is Godot's own.</param>
	/// <param name="LoadHeld">The level still builds behind the load screen, and needs frames of Godot's scene for it.</param>
	/// <param name="Split">The screen is split between two players, by Godot.</param>
	/// <param name="LayerShown">Nothing hid the picture's layer (photo mode and decorating hide every layer).</param>
	/// <param name="GuestHeld">The host holds the guest still, so it makes no pictures.</param>
	/// <param name="NewPicture">A picture arrived in this frame.</param>
	/// <param name="Loading">The game itself says that it still loads what its scene needs (its IsEnginePreLoading).</param>
	/// <param name="Compiling">The driver ended a frame and held it back, as a pipeline of it is still being compiled.</param>
	public readonly record struct Frame(
		bool HasWorld, bool LoadHeld, bool Split, bool LayerShown, bool GuestHeld, bool NewPicture,
		bool Compiling = false, bool Loading = false);

	private bool _have;
	private double _age;       // since the last picture, the guest not held
	private double _silence;   // of that, since the last sign of a driver at work

	private double _covered;   // since the level was built, behind the load screen
	private double _idle;      // of that, without the driver compiling
	private double _sinceHeld = double.PositiveInfinity; // since a frame was held back for a pipeline
	private double _kept;      // since the last picture, or since the level was built, the guest not held
	private int _pictures;     // since the level was built
	private double _lineLeft;  // how long the line about shaders still stays
	private Frame _frame;      // the last one taken in

	/// <summary>
	/// Whether the load screen stays up: this level was loaded behind it and the game does not draw it for good yet.
	/// Already true while the load runs, so the screen does not come down for a frame in between.
	/// </summary>
	public bool HoldsCover { get; private set; }

	/// <summary>Whether the last wait of the load screen ended with its time, not with pictures.</summary>
	public bool CoverRanOut { get; private set; }

	/// <summary>
	/// Whether the last wait, for a picture or behind the load screen, ended at its limit while the driver still
	/// compiled: <see cref="CompilingSeconds"/>. Until the next picture or the next level.
	/// </summary>
	public bool CompilingRanOut { get; private set; }

	/// <summary>
	/// Whether the player has seen nothing new for <see cref="KeptSeconds"/>, in the window or behind the load
	/// screen, because the driver compiles: then a line says so.
	/// </summary>
	public bool WaitsForShaders { get; private set; }

	/// <summary>Whether the picture covers the window now.</summary>
	public bool Shown { get; private set; }

	/// <summary>Whether pictures stopped coming, until one comes again.</summary>
	public bool Stale { get; private set; }

	/// <summary>Whether the driver's pictures are of use in such a frame. Pure.</summary>
	public static bool Wanted(bool hasWorld, bool split) => hasWorld && !split;

	/// <summary>Takes one frame in; returns <see cref="Shown"/>.</summary>
	public bool Step(in Frame frame, double delta)
	{
		_frame = frame;
		double waited = Math.Clamp(delta, 0.0, LongestWaitStep);
		double step = Math.Clamp(delta, 0.0, LongestStep);
		if (!Wanted(frame.HasWorld, frame.Split) || frame.LoadHeld)
		{
			// What is shown next is a picture made after this, never the last one before it.
			_have = false;
			_age = _silence = 0.0;
			Stale = false;
			_covered = _idle = _kept = 0.0;
			_sinceHeld = double.PositiveInfinity;
			_pictures = 0;
			CoverRanOut = CompilingRanOut = false;
			HoldsCover = Wanted(frame.HasWorld, frame.Split) && frame.LoadHeld;
			return Shown = WaitsForShaders = false;
		}

		_sinceHeld = frame.Compiling ? 0.0 : _sinceHeld + step;
		_kept = frame.NewPicture ? 0.0 : frame.GuestHeld ? _kept : _kept + waited;
		if (frame.NewPicture)
		{
			_have = true;
			_age = _silence = 0.0;
			Stale = CompilingRanOut = false;
		}
		else if (_have && !frame.GuestHeld)
		{
			_age += waited;
			_silence = frame.Compiling ? 0.0 : _silence + step;
			// Once Godot draws, only a new picture brings the window back: no going to and fro.
			CompilingRanOut |= !Stale && _silence <= StaleSeconds && _age > CompilingSeconds;
			Stale |= _silence > StaleSeconds || _age > CompilingSeconds;
		}

		if (HoldsCover)
		{
			_covered += waited;
			_idle += _sinceHeld < CompilingLingerSeconds ? 0.0 : step;
			_pictures += frame.NewPicture ? 1 : 0;
			bool drawn = frame.NewPicture && !frame.Loading && _pictures >= CoverPictures;
			CoverRanOut = !drawn && (_idle >= CoverSeconds || _covered >= CoverCompilingSeconds);
			CompilingRanOut |= CoverRanOut && _sinceHeld < CompilingLingerSeconds && _idle < CoverSeconds;
			HoldsCover = !drawn && !CoverRanOut;
		}

		Shown = _have && !Stale && frame.LayerShown;
		WaitsForShaders = (Shown || HoldsCover) && !frame.GuestHeld && _kept >= KeptSeconds &&
			_sinceHeld < CompilingLingerSeconds;
		return Shown;
	}

	/// <summary>
	/// <see cref="Preparing"/> after a <see cref="Step"/>, once a frame: the line then stays for
	/// <see cref="LineSeconds"/> after its wait. It goes at once where it would stand over something else: a film,
	/// photo mode, a pause, Godot's scene or the front end. While the game is held it says nothing at all, with a
	/// count or without: the time since its last frame stands still then, at a wait that is not the player's.
	/// </summary>
	/// <param name="frontEndUp">The game's front end is up, which Godot draws.</param>
	public (uint Ready, uint All)? Line(
		uint stored, uint pending, double sinceFrame, bool filmUp, bool frontEndUp, double delta)
	{
		if (_frame.GuestHeld)
		{
			_lineLeft = 0.0;
			return null;
		}
		if (Preparing(stored, pending, sinceFrame, filmUp, WaitsForShaders) is { } line)
		{
			_lineLeft = LineSeconds;
			return line;
		}
		bool stays = !filmUp && _frame.LayerShown &&
			(_frame.HasWorld ? Shown || HoldsCover : !frontEndUp);
		_lineLeft = stays ? _lineLeft - Math.Clamp(delta, 0.0, LongestWaitStep) : 0.0;
		return _lineLeft > 0.0 ? Preparing(stored, pending, sinceFrame, filmUp, kept: true) : null;
	}
}
