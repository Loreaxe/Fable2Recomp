using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Refii.ClassicWindow;
using Refii.Core;
using Refii.Host;

namespace Refii.Game;

/// <summary>
/// The classic window: the picture the game draws itself, through a graphics driver of the SDK, over the whole window and
/// under Godot's HUD and menus. A part of its own, apart from the Modern and Classic Godot renderers: it
/// exists only where <see cref="CreateIfEnabled"/> makes it, and without it <see cref="HidesScene"/> is false.
/// </summary>
public partial class GameClassicWindow : CanvasLayer
{
	/// <summary>The picture covers the window, so Godot's 3D scene is not drawn (read by <see cref="GameWorld"/>).</summary>
	public static bool HidesScene { get; private set; }

	/// <summary>
	/// This session shows the game's own picture, or will as soon as there is a level: what only Godot's scene
	/// shows changes nothing then (read by the options pages). False once the driver turned out not to work.
	/// </summary>
	public static bool Active { get; private set; }

	/// <summary>The load screen stays up until the game draws the new level itself (read by the load screen).</summary>
	public static bool HoldsCover { get; private set; }

	/// <summary>Whether the host holds the guest still now; its last picture then stays.</summary>
	public Func<bool>? GuestHeld { get; init; }

	/// <summary>Whether a box stands that stops the game's own drawing.</summary>
	public Func<bool>? BoxUp { get; init; }

	private readonly Engine_ClassicWindow _rules = new();
	private readonly Engine_SceneRest _rest = new();
	private Control _root = null!;
	private TextureRect _view = null!;
	private readonly Engine_ClassicWindowTexture _texture = new(HostBridge.TakeGuestPicture);
	private int _pictures;
	private (uint Frames, uint Incomplete, uint Failed) _counts;
	private (uint Frames, uint Incomplete, uint Failed) _countsAtPicture;
	private double _sincePicture;
	private double _sinceBox = double.MaxValue;
	private double _longestFrame;
	private int _gapsReported;
	private double _coverSeconds;
	private bool _guestDraws;
	private bool _asking;
	private bool _firstShown;
	private bool _staleReported;
	private bool _noDriver;
	private Label _preparing = null!;
	private uint _framesEnded;
	private double _sinceFrameEnded;
	private bool _preparingSaid;
	private int _waitsReported;

	/// <summary>The node when this session's settings ask for it, otherwise null.</summary>
	public static GameClassicWindow? CreateIfEnabled(Func<bool> guestHeld, Func<bool> boxUp)
	{
		return Enabled(Engine_RefiiConfig.Read(out _))
			? new GameClassicWindow { Name = "ClassicWindow", GuestHeld = guestHeld, BoxUp = boxUp }
			: null;
	}

	/// <summary>What the guest is started with for it: nothing unless this session's settings ask for the window.</summary>
	public static string[] GuestArguments()
	{
		var values = Engine_RefiiConfig.Read(out string path);
		if (!values.TryGetValue(Engine_ClassicWindow.DriverKey, out string? driver))
		{
			values.TryGetValue(Engine_ClassicWindow.OldPluginKey, out driver);
		}
		string[] arguments = Engine_ClassicWindow.GuestArguments(Enabled(values), driver);
		string[] cache = Enabled(values)
			? CacheArguments(path)
			: Array.Empty<string>();
		if (cache.Length != 0)
		{
			GD.Print($"[classic-window] small graphics card: {string.Join(' ', cache)}");
		}
		return arguments.Concat(cache).ToArray();
	}

	private static string[] CacheArguments(string configPath)
	{
		try
		{
			return Engine_ClassicWindow.CacheArguments(
				Engine_GuestSettings.ReadFile(configPath), System.Environment.GetEnvironmentVariable, Engine_VideoMemory.Megabytes);
		}
		catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
		{
			// Whether the player set a limit is not known, so none of ours is stated.
			GD.PushWarning($"[classic-window] {configPath} could not be read: {error.Message}");
			return Array.Empty<string>();
		}
	}

	private static bool Enabled(IReadOnlyDictionary<string, string> values) => Engine_ClassicWindow.Enabled(
		Engine_RefiiConfig.Bool(values, Engine_ClassicWindow.Key, false), Engine_Title.Active);

	public override void _Ready()
	{
		Active = true;
		// Tree cards are pictures taken of the scene's models, also while it is hidden: they need the full textures.
		Refii.Textures.Engine_SceneTextureRest.Begin(
			Refii.Textures.Engine_SceneTextureRest.Rests(
				Engine_RefiiConfig.String(Engine_RefiiConfig.Read(out _), Refii.Textures.Engine_SceneTextureRest.Key, "auto"),
				Engine_VideoMemory.Megabytes) && !Refii.Level.Engine_TreeCards.On,
			Refii.Textures.Engine_TextureUpload.IsD3D12Driver);

		// Over the window's world and the split view (1), under the UI (5), the load screen (8) and films (10).
		Layer = 2;

		_root = new Control { Name = "ClassicRoot", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
		_root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		AddChild(_root);

		// The bars where the window's shape is not the picture's.
		var backdrop = new ColorRect
		{
			Name = "ClassicBackdrop",
			Color = Colors.Black,
			MouseFilter = Control.MouseFilterEnum.Ignore,
		};
		backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_root.AddChild(backdrop);

		_view = new TextureRect
		{
			Name = "ClassicView",
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
			TextureFilter = CanvasItem.TextureFilterEnum.Linear,
			MouseFilter = Control.MouseFilterEnum.Ignore,
		};
		_view.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_root.AddChild(_view);

		// Over the load screen, as the console's own surfaces stand.
		var over = new CanvasLayer { Name = "PreparingLayer", Layer = Refii.Ui.Engine_UiLoadingScreen.ConsoleLayer };
		_preparing = new Label
		{
			Name = "Preparing",
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Bottom,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			Visible = false,
		};
		_preparing.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_preparing.AddThemeColorOverride("font_color", Colors.White);
		_preparing.AddThemeColorOverride("font_outline_color", Colors.Black);
		over.AddChild(_preparing);
		AddChild(over);
	}

	public override void _Process(double delta)
	{
		if (_noDriver)
		{
			TellThePlayer();
			return;
		}

		if (!_guestDraws)
		{
			// The game's own scene draw is skipped unless it is asked for. Until the boot has started the
			// driver there is nobody to ask, and without it the game must not draw into nothing.
			bool? driver = HostBridge.GuestGpu();
			if (driver == false)
			{
				GD.PushWarning("[classic-window] the graphics driver did not load, or found no device it can use (see the guest's log); Godot draws the scene");
				Active = false;
				_noDriver = true;
				Refii.Textures.Engine_SceneTextureRest.End();
				return;
			}
			_guestDraws = driver == true && HostBridge.SetGuestRender(true);
			if (!_guestDraws)
			{
				RestScene(shown: false, GameSplitView.Active, delta);
				return;
			}
		}

		bool split = GameSplitView.Active;
		bool wanted = Engine_ClassicWindow.Wanted(GameWorld.HasActiveWorld, split);
		if (wanted != _asking && HostBridge.WantGuestPicture(wanted))
		{
			_asking = wanted;
		}

		_sinceBox = BoxUp?.Invoke() == true ? 0.0 : _sinceBox + delta;
		_texture.BoxUp = _sinceBox <= Engine_ClassicWindow.BoxLingerSeconds;
		(bool arrived, bool compiling) = Pictures();
		bool held = GuestHeld?.Invoke() ?? false;
		(uint stored, uint pending) = HostBridge.GuestPipelineProgress();
		ReportGap(arrived, held, delta);
		bool shown = _rules.Step(new Engine_ClassicWindow.Frame(
			HasWorld: GameWorld.HasActiveWorld,
			LoadHeld: GameWorld.CoverHeld,
			Split: split,
			LayerShown: Visible,
			GuestHeld: held,
			NewPicture: arrived,
			Compiling: compiling || pending != 0,
			Loading: _rules.HoldsCover && HostBridge.GetRenderFence() is { BlocksLevelLoad: true }), delta);
		SayPreparing(stored, pending, held, delta);
		ReportCover(delta);
		Report();
		Show(shown);
		RestScene(shown, split, delta);
	}

	/// <summary>The textures of Godot's scene are small while nobody can see it, and come back when it is drawn.</summary>
	private void RestScene(bool shown, bool split, double delta) =>
		Refii.Textures.Engine_SceneTextureRest.Turn(_rest.Step(new Engine_SceneRest.Frame(
			Active: Active,
			HasWorld: GameWorld.HasActiveWorld,
			Covered: GameWorld.CoverHeld || _rules.HoldsCover,
			Shown: shown,
			TwoPlayers: split || Engine_TitleGame.Active.LocalCoop), delta));

	/// <summary>
	/// The player chose Classic and sees Modern: said once, in the first level, where the notices are shown (they
	/// are cleared at a change of level). Then this node is of no more use.
	/// </summary>
	private void TellThePlayer()
	{
		if (!Engine_ClassicWindow.TellsNow(
			levelUp: GameWorld.HasActiveWorld && HostBridge.IsInGame,
			loadScreenUp: GameWorld.CoverHeld || Refii.Ui.Engine_UiLoadingScreen.Up,
			heroStands: HostBridge.HeroEntityAddress() != 0u))
		{
			return;
		}
		GD.Print("[classic-window] the player is told that Classic did not start");
		// To the player at the menus: a notice for nobody in particular waits under a quest's box, which may
		// stand from the first moment of a loaded game, and its time runs out there.
		Refii.Ui.Engine_UiNotices.Post(
			0u, Refii.Ui.Engine_UiModBoxes.Resolve(0), string.Empty, Refii.Text.Engine_OwnWords.Say(Engine_ClassicWindow.NotStartedKey(HostBridge.GuestGpuRefusedCard())), 10f);
		SetProcess(false);
		QueueFree();
	}

	/// <summary>
	/// Says that the driver prepares shaders while the player has nothing new to look at. When a draw waits for a
	/// pipeline of an earlier session the game stands, before the title over a black window. A new one, as with an
	/// empty cache, holds back only the pictures: the last one or the load screen stays, and nothing is counted.
	/// The line outlasts its wait a little, so that it does not blink.
	/// </summary>
	private void SayPreparing(uint stored, uint pending, bool held, double delta)
	{
		uint ended = HostBridge.GuestPictureCounts().Frames;
		_sinceFrameEnded = pending == 0 || ended != _framesEnded ? 0.0 : held ? _sinceFrameEnded : _sinceFrameEnded + delta;
		_framesEnded = ended;

		(uint Ready, uint All)? count = _rules.Line(
			stored, pending, _sinceFrameEnded, GameVideo.FilmUp, HostBridge.FrontEndGuiIsUp, delta);
		if (count is null && !_preparingSaid)
		{
			return;
		}
		string? line = count is not (var ready, var all) ? null
			: all == 0 ? Refii.Text.Engine_OwnWords.Say("REFII_CLASSIC_PREPARING_NEW")
			: Refii.Text.Engine_OwnWords.Say("REFII_CLASSIC_PREPARING", ready, all);
		if (line is not null && !_preparingSaid && _waitsReported < 40)
		{
			_waitsReported++;
			GD.Print("[classic-window] the player is told that shaders are being prepared" +
				(pending != 0 ? $": {stored - pending} of {stored} from earlier sessions are ready" : ", new ones"));
		}
		_preparingSaid = line is not null;
		bool onStartupScreen = Refii.Models.Engine_ShaderWarmup.SayOnStartupScreen(line);
		_preparing.Visible = line is not null && !onStartupScreen;
		if (_preparing.Visible)
		{
			float height = _preparing.GetViewportRect().Size.Y;
			int size = Mathf.Max(12, Mathf.RoundToInt(height * 24f / 720f));
			_preparing.AddThemeFontSizeOverride("font_size", size);
			_preparing.AddThemeConstantOverride("outline_size", Mathf.Max(2, size / 8));
			_preparing.OffsetBottom = -height * 0.06f;
			_preparing.Text = line;
		}
	}

	/// <summary>Whether a picture went into the texture since the last frame, and whether one was held back.</summary>
	private (bool Arrived, bool Compiling) Pictures()
	{
		if (_asking)
		{
			_texture.Ask();
		}
		if (_texture.TakeNewTexture() is { } made)
		{
			Texture2D? before = _view.Texture;
			_view.Texture = made;
			Engine_RdHealth.ClearTextureRdRidSafely(before as Texture2Drd);
		}

		int pictures = _texture.Pictures;
		(uint, uint Incomplete, uint) counts = _asking ? HostBridge.GuestPictureCounts() : _counts;
		(bool, bool) news = (
			_asking && pictures != _pictures && _view.Texture is not null,
			counts.Incomplete != _counts.Incomplete);
		_pictures = pictures;
		_counts = counts;
		return news;
	}

	/// <summary>One line for each longer time without a picture in a shown level, and why; the first few only.</summary>
	private void ReportGap(bool arrived, bool held, double delta)
	{
		if (!arrived)
		{
			_sincePicture += held ? 0.0 : delta;
			_longestFrame = Math.Max(_longestFrame, delta);
			return;
		}
		if ((_rules.Shown || _rules.Stale) && _sincePicture > 0.5 && _gapsReported < 40)
		{
			_gapsReported++;
			GD.Print($"[classic-window] {_sincePicture:0.0} s without a picture: the game ended " +
				$"{_counts.Frames - _countsAtPicture.Frames} frames, {_counts.Incomplete - _countsAtPicture.Incomplete} " +
				$"held back for a pipeline, {_counts.Failed - _countsAtPicture.Failed} not read back; longest frame here {_longestFrame:0.0} s");
		}
		_sincePicture = _longestFrame = 0.0;
		_countsAtPicture = _counts;
	}

	/// <summary>One line when the load screen may come down: how long the game took to draw the level.</summary>
	private void ReportCover(double delta)
	{
		_coverSeconds = _rules.HoldsCover ? _coverSeconds + (GameWorld.CoverHeld ? 0.0 : delta) : _coverSeconds;
		if (HoldsCover && !_rules.HoldsCover)
		{
			GD.Print($"[classic-window] the load screen waited {_coverSeconds:0.0} s for the game to draw the level" +
				(_rules.CoverRanOut
					? _rules.CompilingRanOut
						? $"; the driver still compiles shaders, and {Engine_ClassicWindow.CoverCompilingSeconds:0} s are the limit"
						: "; it did not in time"
					: _rules.Shown ? string.Empty : "; the level was left"));
			_coverSeconds = 0.0;
		}
		HoldsCover = _rules.HoldsCover;
	}

	/// <summary>One line at the first picture shown, and one each time they stop or come again.</summary>
	private void Report()
	{
		if (_rules.Shown && !_firstShown)
		{
			_firstShown = true;
			GD.Print("[classic-window] the game's own picture is in the window");
		}
		if (_rules.Stale != _staleReported)
		{
			_staleReported = _rules.Stale;
			GD.Print(_staleReported
				? _rules.CompilingRanOut
					? $"[classic-window] the driver still compiles shaders after {Engine_ClassicWindow.CompilingSeconds:0} s, which is the limit; Godot draws the scene"
					: $"[classic-window] no picture for {Engine_ClassicWindow.StaleSeconds:0} s; Godot draws the scene"
				: "[classic-window] pictures come again, or the level was left");
		}
	}

	/// <summary>The window's 3D pass follows in the same frame, so neither picture is missing for one.</summary>
	private void Show(bool shown)
	{
		// The HUD keeps to the picture where the window is wider, and the camera's markers where it is narrower.
		Refii.Ui.Engine_UiAspectLock.PictureAspect =
			shown && _view.Texture is { } texture && texture.GetHeight() > 0
				? (float)texture.GetWidth() / texture.GetHeight()
				: float.PositiveInfinity;
		if (_root.Visible != shown)
		{
			_root.Visible = shown;
		}
		if (HidesScene == shown)
		{
			return;
		}
		HidesScene = shown;
		if (GetTree()?.Root is { } window)
		{
			GameWorld.DriveWindowPass(window);
		}
	}

	public override void _ExitTree()
	{
		HidesScene = HoldsCover = Active = false;
		// The game is a process of its own, which ends with its window (GameExit.EndChildProcess).
		Refii.Textures.Engine_SceneTextureRest.End(processEnds: GameChildProcess.IsChild || GameExit.Quitting);
		Refii.Ui.Engine_UiAspectLock.PictureAspect = float.PositiveInfinity;
		if (_asking)
		{
			HostBridge.WantGuestPicture(false);
			_asking = false;
		}
		Texture2D? shown = _view.Texture;
		_view.Texture = null;
		Engine_RdHealth.ClearTextureRdRidSafely(shown as Texture2Drd);
		_texture.Close();
	}
}
