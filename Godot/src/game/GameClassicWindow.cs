using System;
using System.Collections.Generic;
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
		var values = Engine_RefiiConfig.Read(out _);
		if (!values.TryGetValue(Engine_ClassicWindow.DriverKey, out string? driver))
		{
			values.TryGetValue(Engine_ClassicWindow.OldPluginKey, out driver);
		}
		return Engine_ClassicWindow.GuestArguments(Enabled(values), driver);
	}

	private static bool Enabled(IReadOnlyDictionary<string, string> values) => Engine_ClassicWindow.Enabled(
		Engine_RefiiConfig.Bool(values, Engine_ClassicWindow.Key, false), Engine_Title.Active);

	public override void _Ready()
	{
		Active = true;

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
				return;
			}
			_guestDraws = driver == true && HostBridge.SetGuestRender(true);
			if (!_guestDraws)
			{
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
		ReportGap(arrived, held, delta);
		bool shown = _rules.Step(new Engine_ClassicWindow.Frame(
			HasWorld: GameWorld.HasActiveWorld,
			LoadHeld: GameWorld.CoverHeld,
			Split: split,
			LayerShown: Visible,
			GuestHeld: held,
			NewPicture: arrived,
			Compiling: compiling,
			Loading: _rules.HoldsCover && HostBridge.GetRenderFence() is { BlocksLevelLoad: true }), delta);
		ReportCover(delta);
		Report();
		Show(shown);
	}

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
				(_rules.CoverRanOut ? "; it did not in time" : _rules.Shown ? string.Empty : "; the level was left"));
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
				? $"[classic-window] no picture for {Engine_ClassicWindow.StaleSeconds:0} s; Godot draws the scene"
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
