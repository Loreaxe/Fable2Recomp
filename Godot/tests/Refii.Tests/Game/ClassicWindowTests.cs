namespace Refii.Tests;

using GdUnit4;
using Refii.ClassicWindow;
using static GdUnit4.Assertions;

/// <summary>When the window shows the picture the game draws itself.</summary>
[TestSuite]
public class ClassicWindowTests
{
	private const double Frame60 = 1.0 / 60.0;

	private static readonly Engine_ClassicWindow.Frame Playing = new(
		HasWorld: true, LoadHeld: false, Split: false, LayerShown: true, GuestHeld: false, NewPicture: false);

	private static Engine_ClassicWindow WithPicture()
	{
		var rules = new Engine_ClassicWindow();
		rules.Step(Playing with { NewPicture = true }, Frame60);
		return rules;
	}

	/// <summary>The same frame over and over for so many seconds; whether the picture is shown after it.</summary>
	private static bool For(Engine_ClassicWindow rules, Engine_ClassicWindow.Frame frame, double seconds)
	{
		int frames = (int)System.Math.Round(seconds / 0.05);
		for (int i = 0; i < frames; i++)
		{
			rules.Step(frame, 0.05);
		}
		return rules.Shown;
	}

	[TestCase]
	public void ItExistsOnlyWithTheSettingInBothGames()
	{
		foreach (Refii.Core.Engine_Title title in Refii.Core.Engine_Title.All)
		{
			AssertThat(Engine_ClassicWindow.Supports(title)).OverrideFailureMessage(title.Folder).IsTrue();
			AssertThat(Engine_ClassicWindow.Enabled(true, title)).IsTrue();
			AssertThat(Engine_ClassicWindow.Enabled(false, title)).IsFalse();
		}
	}

	[TestCase]
	public void TheGameIsStartedWithADriverUnlessTheConfigNamesOne()
	{
		foreach (string? none in new[] { null, "", " ", "\"\"", "none", "\"none\"" })
		{
			AssertThat(string.Join(' ', Engine_ClassicWindow.GuestArguments(true, none))).IsEqual("--gpu.driver=any");
			AssertThat(Engine_ClassicWindow.GuestArguments(false, none).Length).IsEqual(0);
		}
		AssertThat(Engine_ClassicWindow.GuestArguments(true, "\"vulkan\"").Length).IsEqual(0);
	}

	/// <summary>
	/// The game's CPU reads its own brightness: "none" for the readback, which a config may hold, is not used while
	/// the game draws. It is replaced once the driver is there, before the game's first thread runs.
	/// </summary>
	[TestCase]
	public void AReadbackThatIsOffIsNotUsedWhileTheGameDraws()
	{
		string module = RepoSourceHelper.ReadRepoFile("src/host/guest_gpu.h");
		int kept = module.IndexOf("KeepReadbackOn(REX_SETTINGS())", System.StringComparison.Ordinal);
		AssertThat(kept).IsGreater(module.IndexOf("graphics->HasDriver()", System.StringComparison.Ordinal));
		AssertThat(module.IndexOf("RefiiVfsSetGuestGpuPresent(present", System.StringComparison.Ordinal)).IsGreater(kept);
	}

	[TestCase("librexgpu-xenos-vulkan.so")]
	[TestCase("librexgpu-xenos-vulkanrd.so")]
	[TestCase("rexgpu-xenos-d3d12.dll")]
	[TestCase("rexgpu-xenos-vulkan.dll")]
	[TestCase("librexgpu-xenos-vulkan.dylib")]
	public void TheDriverIsFoundUnderItsNameOnEverySystem(string file)
	{
		string directory = System.IO.Directory.CreateTempSubdirectory("refii-driver-").FullName;
		try
		{
			AssertThat(Engine_ClassicWindow.HasDriver(directory)).IsFalse();
			// The part every driver needs, and the old plugin, draw nothing.
			foreach (string other in new[] { "librexgpu.so", "librexgpu-xenos.so", "librexgpu-xenos-null.so" })
			{
				System.IO.File.WriteAllText(System.IO.Path.Combine(directory, other), string.Empty);
			}
			AssertThat(Engine_ClassicWindow.Offered(directory)).IsFalse();
			System.IO.File.WriteAllText(System.IO.Path.Combine(directory, file), string.Empty);
			AssertThat(Engine_ClassicWindow.HasDriver(directory)).IsTrue();
			AssertThat(Engine_ClassicWindow.Offered(directory)).IsEqual(System.OperatingSystem.IsLinux());
		}
		finally
		{
			System.IO.Directory.Delete(directory, recursive: true);
		}
		AssertThat(Engine_ClassicWindow.HasDriver(string.Empty)).IsFalse();
	}

	/// <summary>
	/// Neither of the driver's two paths is refused by the host, and a card that has none of them gets the scene
	/// from Godot and words that name the card.
	/// </summary>
	[TestCase]
	public void ACardTheDriverCannotUseGetsGodotsScene()
	{
		AssertThat(RepoSourceHelper.ReadRepoFile("src/runtime/src/core/locked_settings.cpp").Contains("interlock")).IsFalse();
		string module = RepoSourceHelper.ReadRepoFile("src/host/guest_gpu.h");
		int refused = module.IndexOf("RefiiVfsSetGuestGpuRefused(refused", System.StringComparison.Ordinal);
		AssertThat(refused).IsGreater(0);
		AssertThat(module.IndexOf("RefiiVfsSetGuestGpuPresent(present", System.StringComparison.Ordinal)).IsGreater(refused);
		AssertThat(Engine_ClassicWindow.NotStartedKey(cardRefused: true)).IsEqual("REFII_CLASSIC_NOT_ON_THIS_CARD");
		AssertThat(Engine_ClassicWindow.NotStartedKey(cardRefused: false)).IsEqual("REFII_CLASSIC_NOT_STARTED");
	}

	/// <summary>Not on Fable 3's title screen, a level without a hero, and not under a load screen.</summary>
	[TestCase]
	public void TheNoticeWaitsUntilItCanBeRead()
	{
		AssertThat(Engine_ClassicWindow.TellsNow(levelUp: true, loadScreenUp: false, heroStands: true)).IsTrue();
		AssertThat(Engine_ClassicWindow.TellsNow(levelUp: true, loadScreenUp: false, heroStands: false)).IsFalse();
		AssertThat(Engine_ClassicWindow.TellsNow(levelUp: true, loadScreenUp: true, heroStands: true)).IsFalse();
		AssertThat(Engine_ClassicWindow.TellsNow(levelUp: false, loadScreenUp: false, heroStands: true)).IsFalse();
	}

	/// <summary>Fable 3's box shows the first channel that holds a message, and a quest's stands behind the 3rd.</summary>
	[TestCase]
	public void TheNoticeStandsInFrontOfAQuestsMessageInFable3()
		=> AssertThat(RepoSourceHelper.ReadRepoFile("Fable3/src/hooks/src/mod_lua_hooks.cpp")).Contains("constexpr uint32_t kTopBoxChannel = 3u;");

	/// <summary>A quest's box that stands when the level comes up does not hide the notice for its whole time.</summary>
	[TestCase]
	public void TheNoticeStandsOverAQuestsBox()
	{
		string window = RepoSourceHelper.ReadRepoFile("Godot/src/game/GameClassicWindow.cs");
		AssertThat(window).Contains("Engine_UiModBoxes.Resolve(0), string.Empty,");
		int player = Refii.Ui.Engine_UiModBoxes.Resolve(0);
		AssertThat(player).IsBetween(1, 2);
		AssertThat(Refii.Ui.Engine_HudLayout.NoticeOverBox(hostNoticeUp: true, player, boxShowsA: false, boxShowsY: false)).IsTrue();
	}

	/// <summary>What the player is told has words of its own in both games.</summary>
	[TestCase]
	public void BothGamesHaveTheWords()
	{
		foreach (string key in new[] { "REFII_CLASSIC_NOT_STARTED", "REFII_CLASSIC_NOT_ON_THIS_CARD", "REFII_CLASSIC_PREPARING", "REFII_CLASSIC_PREPARING_NEW", "REFII_NOT_IN_CLASSIC" })
		{
			AssertThat(string.IsNullOrEmpty(Refii.Text.Engine_OwnWords.Shared.Get(key, "en-uk"))).OverrideFailureMessage(key).IsFalse();
		}
	}

	/// <summary>
	/// The line about shaders comes while the game stands for stored ones, or while one picture is kept too long.
	/// It counts those that are ready, and has no numbers where none are known.
	/// </summary>
	[TestCase]
	public void AWaitForShadersIsSaid()
	{
		const double Long = Engine_ClassicWindow.PreparingSeconds;
		AssertThat(Engine_ClassicWindow.Preparing(312u, 192u, Long, filmUp: false, kept: false) == (120u, 312u)).IsTrue();
		AssertThat(Engine_ClassicWindow.Preparing(312u, 192u, Long * 0.5, filmUp: false, kept: false) is null).IsTrue();
		AssertThat(Engine_ClassicWindow.Preparing(312u, 192u, Long, filmUp: true, kept: true) is null).IsTrue();
		AssertThat(Engine_ClassicWindow.Preparing(312u, 0u, Long, filmUp: false, kept: false) is null).IsTrue();
		AssertThat(Engine_ClassicWindow.Preparing(0u, 0u, Long, filmUp: false, kept: false) is null).IsTrue();

		// The game goes on ending frames, so only the kept picture says that it is a wait.
		AssertThat(Engine_ClassicWindow.Preparing(312u, 192u, 0.0, filmUp: false, kept: true) == (120u, 312u)).IsTrue();
		AssertThat(Engine_ClassicWindow.Preparing(312u, 0u, 0.0, filmUp: false, kept: true) == (0u, 0u)).IsTrue();
		AssertThat(Engine_ClassicWindow.Preparing(0u, 0u, 0.0, filmUp: false, kept: true) == (0u, 0u)).IsTrue();
		AssertThat(Engine_ClassicWindow.Preparing(0u, 0u, 0.0, filmUp: true, kept: true) is null).IsTrue();
		foreach (string culture in Refii.Text.Engine_OwnWords.Cultures)
		{
			string counted = Refii.Text.Engine_OwnWords.Shared.Get("REFII_CLASSIC_PREPARING", culture)!;
			AssertThat(string.Format(counted, 120u, 312u)).OverrideFailureMessage(culture).Contains("120 / 312");
			AssertThat(Refii.Text.Engine_OwnWords.Shared.Get("REFII_CLASSIC_PREPARING_NEW", culture) ?? string.Empty)
				.OverrideFailureMessage(culture).IsEqual(counted.Replace(" {0} / {1}", string.Empty));
		}

		string window = RepoSourceHelper.ReadRepoFile("Godot/src/game/GameClassicWindow.cs");
		AssertThat(window).Contains("_sinceFrameEnded, GameVideo.FilmUp, HostBridge.FrontEndGuiIsUp, delta)");
		AssertThat(window).Contains("Say(\"REFII_CLASSIC_PREPARING_NEW\")");
	}

	/// <summary>An empty cache on a first start: every frame is held back for a new pipeline, none is stored.</summary>
	[TestCase]
	public void AKeptPictureIsExplainedWhileTheDriverCompiles()
	{
		Engine_ClassicWindow rules = WithPicture();
		Engine_ClassicWindow.Frame compiling = Playing with { Compiling = true };
		For(rules, compiling, Engine_ClassicWindow.KeptSeconds - 0.2);
		AssertThat(rules.WaitsForShaders).IsFalse();
		For(rules, compiling, 0.4);
		AssertThat(rules.WaitsForShaders).IsTrue();

		// It stays between two held back frames, and until the wait has its end, one way or the other.
		for (int i = 0; i < 20; i++)
		{
			rules.Step(compiling, Frame60);
			For(rules, Playing, 1.5);
			AssertThat(rules.WaitsForShaders).IsTrue();
		}
		rules.Step(Playing with { NewPicture = true }, Frame60);
		AssertThat(rules.WaitsForShaders).IsFalse();
		For(rules, compiling, Engine_ClassicWindow.CompilingSeconds - 0.1);
		AssertThat(rules.WaitsForShaders).IsTrue();
		For(rules, compiling, 0.3);
		AssertThat(rules.Shown || rules.WaitsForShaders).IsFalse();
	}

	/// <summary>Three seconds are the player's, also where Godot has only four frames a second left.</summary>
	[TestCase]
	public void AKeptPictureIsExplainedInTimeOnASlowComputer()
	{
		Engine_ClassicWindow rules = WithPicture();
		for (int i = 0; i < 11; i++)
		{
			rules.Step(Playing with { Compiling = true }, 0.25);
			AssertThat(rules.WaitsForShaders).IsFalse();
		}
		rules.Step(Playing with { Compiling = true }, 0.25);
		AssertThat(rules.WaitsForShaders).IsTrue();
	}

	/// <summary>
	/// The limit is three minutes of the player's time at any rate of frames, for the last picture and for the load
	/// screen. A PC that slept in between counts as one second, not as the whole wait.
	/// </summary>
	[TestCase(0.25)]
	[TestCase(0.5)]
	[TestCase(1.0)]
	public void TheLimitIsRealTimeOnASlowComputerToo(double frame)
	{
		Engine_ClassicWindow.Frame compiling = Playing with { Compiling = true };
		Engine_ClassicWindow playing = WithPicture();
		var loading = new Engine_ClassicWindow();
		loading.Step(Playing with { LoadHeld = true }, Frame60);
		playing.Step(compiling, 3600.0);
		loading.Step(compiling, 3600.0);

		int frames = (int)((Engine_ClassicWindow.CompilingSeconds - Engine_ClassicWindow.LongestWaitStep) / frame);
		for (int i = 0; i < frames - 1; i++)
		{
			playing.Step(compiling, frame);
			loading.Step(compiling, frame);
		}
		AssertThat(playing.Shown && loading.HoldsCover).IsTrue();
		AssertThat(playing.CompilingRanOut || loading.CompilingRanOut).IsFalse();
		for (int i = 0; i < 2; i++)
		{
			playing.Step(compiling, frame);
			loading.Step(compiling, frame);
		}
		AssertThat(playing.Shown || loading.HoldsCover).IsFalse();
		AssertThat(playing.CompilingRanOut && loading.CompilingRanOut).IsTrue();
	}

	/// <summary>A load screen without a compiling driver waits as before: its time does not run out faster.</summary>
	[TestCase]
	public void ALoadScreenWithoutShadersKeepsItsTimeOnASlowComputer()
	{
		var rules = new Engine_ClassicWindow();
		rules.Step(Playing with { LoadHeld = true }, Frame60);
		for (int i = 0; i < 100; i++)
		{
			rules.Step(Playing with { Loading = true }, 0.25);
		}
		AssertThat(rules.HoldsCover).IsTrue();
	}

	private static bool LineAfter(
		Engine_ClassicWindow rules, Engine_ClassicWindow.Frame frame, double delta = 0.05,
		bool filmUp = false, bool frontEndUp = false)
	{
		rules.Step(frame, delta);
		return rules.Line(0u, 0u, 0.0, filmUp, frontEndUp, delta) is not null;
	}

	private static Engine_ClassicWindow WithLine()
	{
		Engine_ClassicWindow rules = WithPicture();
		for (int i = 0; i < 80; i++)
		{
			LineAfter(rules, Playing with { Compiling = true });
		}
		AssertThat(rules.WaitsForShaders).IsTrue();
		return rules;
	}

	/// <summary>One picture gets through every few seconds: the line comes once and stands still.</summary>
	[TestCase(3.2, 0.05)]
	[TestCase(4.0, 0.05)]
	[TestCase(5.5, 0.05)]
	[TestCase(9.0, 0.05)]
	[TestCase(4.0, 0.25)]
	[TestCase(5.0, 1.0)]
	[TestCase(6.3, 0.7)]
	[TestCase(5.4, 0.9)]
	[TestCase(5.7, 0.95)]
	public void TheLineAboutShadersDoesNotBlink(double apart, double frame)
	{
		Engine_ClassicWindow rules = WithPicture();
		int each = (int)System.Math.Round(apart / frame);
		int changes = 0;
		bool before = false;
		for (int i = 1; i <= each * 10; i++)
		{
			bool line = LineAfter(rules, Playing with { Compiling = true, NewPicture = i % each == 0 }, frame);
			changes += line != before ? 1 : 0;
			before = line;
		}
		AssertThat(changes).IsEqual(1);

		// Once pictures come for good it goes, and does not return.
		for (double t = 0.0; t < Engine_ClassicWindow.LineSeconds + frame; t += frame)
		{
			before = LineAfter(rules, Playing with { NewPicture = true }, frame);
		}
		AssertThat(before).IsFalse();
	}

	/// <summary>The time a line stays is for the game's own picture and the load screen, nothing else.</summary>
	[TestCase]
	public void TheLineAboutShadersGoesAtOnceWhereItDoesNotBelong()
	{
		Engine_ClassicWindow.Frame picture = Playing with { NewPicture = true };
		AssertThat(LineAfter(WithLine(), picture)).IsTrue();
		AssertThat(LineAfter(WithLine(), picture with { HasWorld = false })).IsTrue();

		void Gone(Engine_ClassicWindow.Frame frame, bool filmUp = false, bool frontEndUp = false)
		{
			// Whether the wait still ran or was over a moment ago, and it does not come back afterwards.
			foreach (bool over in new[] { false, true })
			{
				Engine_ClassicWindow rules = WithLine();
				if (over)
				{
					AssertThat(LineAfter(rules, picture)).IsTrue();
				}
				AssertThat(LineAfter(rules, frame, filmUp: filmUp, frontEndUp: frontEndUp))
					.OverrideFailureMessage($"{frame} film {filmUp} front end {frontEndUp}").IsFalse();
				AssertThat(LineAfter(rules, picture)).IsFalse();
			}
		}

		Gone(Playing with { Compiling = true }, filmUp: true);
		Gone(picture, filmUp: true);
		Gone(Playing with { Compiling = true, LayerShown = false });
		Gone(Playing with { GuestHeld = true });
		Gone(Playing with { Split = true });
		Gone(Playing with { HasWorld = false }, frontEndUp: true);

		// Godot's scene comes up at the limit, and when the driver falls silent.
		Engine_ClassicWindow limit = WithLine();
		Engine_ClassicWindow silent = WithLine();
		int shown = 0;
		for (int i = 0; i < 4000; i++)
		{
			AssertThat(LineAfter(limit, Playing with { Compiling = true })).IsEqual(limit.Shown);
			bool line = LineAfter(silent, Playing);
			AssertThat(!line || silent.Shown).IsTrue();
			shown += limit.Shown ? 1 : 0;
		}
		AssertThat(shown).IsBetween(3400, 3600);
		AssertThat(limit.Stale && silent.Stale).IsTrue();
	}

	/// <summary>Before the title the game stands for stored pipelines, one after the other, over a black window.</summary>
	[TestCase]
	public void TheLineBeforeTheTitleStaysBetweenTwoWaits()
	{
		var rules = new Engine_ClassicWindow();
		Engine_ClassicWindow.Frame front = Playing with { HasWorld = false };
		rules.Step(front, 0.05);
		AssertThat(rules.Line(312u, 192u, 1.2, false, false, 0.05) == (120u, 312u)).IsTrue();
		rules.Step(front, 0.05);
		AssertThat(rules.Line(312u, 190u, 0.0, false, false, 0.05) == (122u, 312u)).IsTrue();
		rules.Step(front, 0.05);
		AssertThat(rules.Line(312u, 190u, 0.0, false, true, 0.05) is null).IsTrue();
	}

	/// <summary>
	/// A pause while the game stands for stored pipelines, in a level and before the title: the time since its last
	/// frame stands still, so the count would stay over the paused game. It comes back with the game.
	/// </summary>
	[TestCase(true)]
	[TestCase(false)]
	public void TheLineWithACountGoesWhileTheGameIsHeld(bool hasWorld)
	{
		Engine_ClassicWindow rules = WithPicture();
		Engine_ClassicWindow.Frame waiting = Playing with { HasWorld = hasWorld, Compiling = true };
		rules.Step(waiting, 0.05);
		AssertThat(rules.Line(312u, 192u, 1.2, false, false, 0.05) == (120u, 312u)).IsTrue();
		for (int i = 0; i < 3; i++)
		{
			rules.Step(waiting with { GuestHeld = true }, 0.05);
			AssertThat(rules.Line(312u, 192u, 1.2, false, false, 0.05) is null).IsTrue();
		}
		rules.Step(waiting, 0.05);
		AssertThat(rules.Line(312u, 192u, 0.0, false, false, 0.05) is null).IsTrue();
		AssertThat(rules.Line(312u, 192u, 1.2, false, false, 0.05) == (120u, 312u)).IsTrue();
	}

	[TestCase]
	public void AKeptPictureForAnotherReasonIsNotCalledShaders()
	{
		// A driver that stopped, seen at four frames a second: its silence is not yet long enough for Godot's scene.
		Engine_ClassicWindow rules = WithPicture();
		for (int i = 0; i < 16; i++)
		{
			rules.Step(Playing, 0.25);
			AssertThat(rules.Shown && !rules.WaitsForShaders).IsTrue();
		}

		// The game held by a pause, and the picture hidden by photo mode.
		rules = WithPicture();
		For(rules, Playing with { Compiling = true }, 5.0);
		AssertThat(rules.WaitsForShaders).IsTrue();
		rules.Step(Playing with { GuestHeld = true }, Frame60);
		AssertThat(rules.WaitsForShaders).IsFalse();
		rules.Step(Playing with { Compiling = true, LayerShown = false }, Frame60);
		AssertThat(rules.WaitsForShaders).IsFalse();
		rules.Step(Playing with { Compiling = true }, Frame60);
		AssertThat(rules.WaitsForShaders).IsTrue();
		rules.Step(Playing with { HasWorld = false, Compiling = true }, Frame60);
		AssertThat(rules.WaitsForShaders).IsFalse();
	}

	/// <summary>The first level of a first start: the load screen stands, and there is no picture yet.</summary>
	[TestCase]
	public void ALoadScreenThatWaitsForShadersSaysSo()
	{
		var rules = new Engine_ClassicWindow();
		For(rules, Playing with { LoadHeld = true, Compiling = true }, 10.0);
		AssertThat(rules.WaitsForShaders).IsFalse();
		For(rules, Playing with { Loading = true }, 5.0);
		AssertThat(rules.HoldsCover && !rules.WaitsForShaders).IsTrue();
		rules.Step(Playing with { Compiling = true }, Frame60);
		AssertThat(rules.HoldsCover && rules.WaitsForShaders).IsTrue();
		For(rules, Playing, Engine_ClassicWindow.CompilingLingerSeconds + 0.1);
		AssertThat(rules.HoldsCover && !rules.WaitsForShaders).IsTrue();
	}

	/// <summary>
	/// A draw that waits for a stored pipeline ends no frame and holds none back. That is a driver at work, so the
	/// game's last picture stays instead of Godot's scene coming up in the middle.
	/// </summary>
	[TestCase]
	public void AWaitForStoredShadersIsNoStoppedDriver()
	{
		Engine_ClassicWindow rules = WithPicture();
		AssertThat(For(rules, Playing with { Compiling = true }, 10.0)).IsTrue();
		AssertThat(For(rules, Playing, 10.0)).IsFalse();
	}

	/// <summary>Fable 3's load screen stays as it was while the game has not drawn the new level.</summary>
	[TestCase]
	public void AHeldCoverRisesAndDoesNotGoDown()
	{
		AssertThat(Refii.Ui.Engine_UiLoadingArt.HeldCover(0.4f, 0.2f, held: true)).IsEqual(0.4f);
		AssertThat(Refii.Ui.Engine_UiLoadingArt.HeldCover(0.4f, 1f, held: true)).IsEqual(1f);
		AssertThat(Refii.Ui.Engine_UiLoadingArt.HeldCover(0.4f, 1f, held: false)).IsEqual(0.4f);
		AssertThat(Refii.Ui.Engine_UiLoadingArt.HeldCover(0.4f, float.NaN, held: true)).IsEqual(0.4f);
	}

	/// <summary>One icon each: the game's in its picture, or Godot's where the game's picture has none.</summary>
	[TestCase]
	public void AWorldIconIsDrawnOnce()
	{
		AssertThat(Engine_ClassicWindow.GameDrawsIcon(pictureShown: true, onHudElement: false)).IsTrue();
		AssertThat(Engine_ClassicWindow.GameDrawsIcon(pictureShown: true, onHudElement: true)).IsFalse();
		AssertThat(Engine_ClassicWindow.GameDrawsIcon(pictureShown: false, onHudElement: false)).IsFalse();
		AssertThat(Engine_ClassicWindow.GameDrawsIcon(pictureShown: false, onHudElement: true)).IsFalse();

		var heart = new Refii.Host.HostBridge.WorldSprite(22u, 1u, Godot.Colors.White, 7u, true, false,
			Godot.Vector3.Zero, 1f, 0f, 0f, "Barry", string.Empty);
		var game = new System.Collections.Generic.List<Refii.Host.HostBridge.WorldSprite> { heart };
		var drawn = new System.Collections.Generic.List<Refii.Ui.Engine_HudWorldSprites.Sprite>();
		Refii.Ui.Engine_HudModMarkers.Compose(drawn, game, 1, false, false, false, _ => null, 0.0, gameDraws: true);
		AssertThat(drawn.Count).IsEqual(0);
		Refii.Ui.Engine_HudModMarkers.Compose(drawn, game, 1, false, false, false, _ => null, 0.0);
		AssertThat(drawn.Count).IsEqual(1);
	}

	[TestCase]
	public void MarkersLieOnThePictureInANarrowerWindow()
	{
		const float picture = 16f / 9f;
		foreach (float window in new[] { picture, 21f / 9f, 32f / 9f })
		{
			AssertThat(Engine_ClassicWindow.HorizontalFov(45f, window, picture).HasValue).IsFalse();
		}
		// Without a picture of another shape there is nothing to correct.
		AssertThat(Engine_ClassicWindow.HorizontalFov(45f, 4f / 3f, float.PositiveInfinity).HasValue).IsFalse();

		foreach (float window in new[] { 16f / 10f, 4f / 3f })
		{
			float across = Engine_ClassicWindow.HorizontalFov(45f, window, picture)!.Value;
			// A point at the top edge of the picture, seen by a camera with that angle over the window's width.
			double slope = System.Math.Tan(45.0 * System.Math.PI / 360.0);
			double ofWindowWidth = slope / System.Math.Tan(across * System.Math.PI / 360.0);
			AssertThat(ofWindowWidth).IsEqualApprox(1.0 / picture, 1e-5);
		}
	}

	[TestCase]
	public void UnderABoxADarkenedPictureDoesNotReplaceTheLastOne()
	{
		byte[] picture = new byte[1280 * 720 * 4];
		for (int i = 0; i < picture.Length; i++)
		{
			picture[i] = (byte)(i % 4 == 3 ? 255 : 100); // the unused fourth byte says nothing
		}
		double before = Engine_ClassicWindow.Brightness(picture);
		AssertThat(before).IsEqualApprox(100.0, 1e-9);
		AssertThat(Engine_ClassicWindow.Brightness(default)).IsEqual(0.0);

		// The game darkens its last picture again and again; one it still draws under the box stays as bright.
		AssertThat(Engine_ClassicWindow.PassesOver(true, 80.0, before)).IsTrue();
		AssertThat(Engine_ClassicWindow.PassesOver(true, 0.0, before)).IsTrue();
		AssertThat(Engine_ClassicWindow.PassesOver(true, 97.0, before)).IsFalse();

		// Without a box the game may go dark as it likes, and a black scene before the box holds nothing back.
		AssertThat(Engine_ClassicWindow.PassesOver(false, 0.0, before)).IsFalse();
		AssertThat(Engine_ClassicWindow.PassesOver(true, 0.0, 0.0)).IsFalse();
	}

	[TestCase]
	public void GodotDrawsUntilTheFirstPicture()
	{
		var rules = new Engine_ClassicWindow();
		AssertThat(rules.Step(Playing, 10.0)).IsFalse();
		AssertThat(rules.Stale).IsFalse();
		AssertThat(rules.Step(Playing with { NewPicture = true }, Frame60)).IsTrue();
		AssertThat(rules.Step(Playing, Frame60)).IsTrue();
	}

	[TestCase]
	public void AfterALoadOnlyANewPictureIsShown()
	{
		Engine_ClassicWindow rules = WithPicture();
		AssertThat(rules.Step(Playing with { LoadHeld = true, NewPicture = true }, Frame60)).IsFalse();
		AssertThat(rules.Step(Playing, Frame60)).IsFalse();
		AssertThat(rules.Step(Playing with { NewPicture = true }, Frame60)).IsTrue();
	}

	[TestCase]
	public void TheFrontEndAndTheSplitScreenAreGodots()
	{
		Engine_ClassicWindow rules = WithPicture();
		AssertThat(rules.Step(Playing with { Split = true }, Frame60)).IsFalse();
		AssertThat(rules.Step(Playing, Frame60)).IsFalse();
		rules = WithPicture();
		AssertThat(rules.Step(Playing with { HasWorld = false }, Frame60)).IsFalse();
		AssertThat(rules.Step(Playing, Frame60)).IsFalse();
		AssertThat(Engine_ClassicWindow.Wanted(hasWorld: true, split: false)).IsTrue();
		AssertThat(Engine_ClassicWindow.Wanted(hasWorld: true, split: true)).IsFalse();
		AssertThat(Engine_ClassicWindow.Wanted(hasWorld: false, split: false)).IsFalse();
	}

	[TestCase]
	public void AHiddenLayerBringsGodotsSceneBackAndReturnsWithoutANewPicture()
	{
		Engine_ClassicWindow rules = WithPicture();
		AssertThat(For(rules, Playing with { LayerShown = false, GuestHeld = true }, 60.0)).IsFalse();
		AssertThat(rules.Step(Playing, Frame60)).IsTrue();
	}

	[TestCase]
	public void TheLastPictureStaysWhileTheDriverCompilesButNotForEver()
	{
		// Frames held back, one now and then.
		Engine_ClassicWindow rules = WithPicture();
		for (int second = 0; second < 170; second++)
		{
			AssertThat(rules.Step(Playing with { Compiling = true }, Frame60)).IsTrue();
			AssertThat(For(rules, Playing, 1.0)).IsTrue();
		}

		// It stops while compiling: two seconds without any sign of it. Then only a picture counts.
		rules = WithPicture();
		AssertThat(For(rules, Playing with { Compiling = true }, 5.0)).IsTrue();
		AssertThat(For(rules, Playing, Engine_ClassicWindow.StaleSeconds - 0.1)).IsTrue();
		AssertThat(For(rules, Playing, 0.2)).IsFalse();
		AssertThat(rules.CompilingRanOut).IsFalse();
		AssertThat(rules.Step(Playing with { Compiling = true }, Frame60)).IsFalse();
		AssertThat(rules.Step(Playing with { NewPicture = true }, Frame60)).IsTrue();

		// A pipeline that never comes.
		AssertThat(For(rules, Playing with { Compiling = true }, Engine_ClassicWindow.CompilingSeconds - 0.1)).IsTrue();
		AssertThat(rules.CompilingRanOut).IsFalse();
		AssertThat(For(rules, Playing with { Compiling = true }, 0.2)).IsFalse();
		// The log says that it was the limit, until a picture comes.
		AssertThat(rules.CompilingRanOut).IsTrue();
		AssertThat(rules.Step(Playing with { NewPicture = true }, Frame60)).IsTrue();
		AssertThat(rules.CompilingRanOut).IsFalse();
	}

	/// <summary>
	/// One wait of over a minute and a half, on a slow processor with an empty cache: neither the last picture nor
	/// the load screen gives way to Godot's own scene. The frames that show it are a second and a half apart.
	/// </summary>
	[TestCase]
	public void ALongCompileNeverShowsGodotsScene()
	{
		Engine_ClassicWindow playing = WithPicture();
		var loading = new Engine_ClassicWindow();
		loading.Step(Playing with { LoadHeld = true }, Frame60);
		for (int i = 0; i < 70; i++)
		{
			playing.Step(Playing with { Compiling = true }, Frame60);
			loading.Step(Playing with { Compiling = true }, Frame60);
			AssertThat(For(playing, Playing, 1.5)).IsTrue();
			For(loading, Playing, 1.5);
			AssertThat(loading.HoldsCover).IsTrue();
		}
		AssertThat(playing.CompilingRanOut || loading.CompilingRanOut || loading.CoverRanOut).IsFalse();
	}

	[TestCase]
	public void OneLongFrameOfGodotsIsNotASilentDriver()
	{
		Engine_ClassicWindow rules = WithPicture();
		AssertThat(rules.Step(Playing, 16.0)).IsTrue();
		AssertThat(rules.Stale).IsFalse();
	}

	[TestCase]
	public void AStoppedDriverGivesTheWindowBackAndAHeldGuestDoesNot()
	{
		Engine_ClassicWindow rules = WithPicture();
		AssertThat(For(rules, Playing with { GuestHeld = true }, 60.0)).IsTrue();
		AssertThat(For(rules, Playing, Engine_ClassicWindow.StaleSeconds - 0.1)).IsTrue();
		AssertThat(For(rules, Playing, 0.2)).IsFalse();
		AssertThat(rules.Stale).IsTrue();
		AssertThat(rules.Step(Playing with { NewPicture = true }, Frame60)).IsTrue();
		AssertThat(rules.Stale).IsFalse();
	}

	[TestCase]
	public void TheLoadScreenStaysUntilTheGameHasLoadedAndDraws()
	{
		var rules = new Engine_ClassicWindow();
		rules.Step(Playing with { LoadHeld = true }, Frame60);
		AssertThat(rules.HoldsCover).IsTrue();
		// What the game does: some pictures at once, then ten seconds of loading meshes with none or one.
		for (int i = 0; i < 17; i++)
		{
			rules.Step(Playing with { NewPicture = true, Loading = i > 3 }, Frame60);
		}
		For(rules, Playing with { Loading = true }, 10.0);
		for (int i = 0; i < Engine_ClassicWindow.CoverPictures; i++)
		{
			rules.Step(Playing with { NewPicture = true, Loading = true }, Frame60);
		}
		AssertThat(rules.HoldsCover).IsTrue();
		// Loaded, but what is shown must be a picture made after it.
		rules.Step(Playing, Frame60);
		AssertThat(rules.HoldsCover).IsTrue();
		rules.Step(Playing with { NewPicture = true }, Frame60);
		AssertThat(rules.HoldsCover).IsFalse();
		AssertThat(rules.CoverRanOut).IsFalse();
		AssertThat(rules.Shown).IsTrue();
		// Only a load brings it back, not a later gap.
		For(rules, Playing, 40.0);
		AssertThat(rules.HoldsCover).IsFalse();
		rules.Step(Playing with { LoadHeld = true }, Frame60);
		AssertThat(rules.HoldsCover).IsTrue();
	}

	[TestCase]
	public void TheFirstPicturesOfALevelDoNotTakeTheLoadScreenDown()
	{
		var rules = new Engine_ClassicWindow();
		rules.Step(Playing with { LoadHeld = true, NewPicture = true }, Frame60);
		for (int i = 1; i < Engine_ClassicWindow.CoverPictures; i++)
		{
			rules.Step(Playing with { NewPicture = true }, Frame60);
			AssertThat(rules.HoldsCover).IsTrue();
		}
		rules.Step(Playing with { NewPicture = true }, Frame60);
		AssertThat(rules.HoldsCover).IsFalse();
	}

	[TestCase]
	public void TheLoadScreenWaitsWhilePipelinesAreCompiled()
	{
		var rules = new Engine_ClassicWindow();
		rules.Step(Playing with { LoadHeld = true }, Frame60);
		// A frame held back every fifth of a second, for longer than the screen waits otherwise.
		for (int i = 0; i < 60 * 30; i++)
		{
			rules.Step(Playing with { Compiling = i % 12 == 0 }, Frame60);
		}
		AssertThat(rules.HoldsCover).IsTrue();
		for (int i = 0; i < Engine_ClassicWindow.CoverPictures; i++)
		{
			rules.Step(Playing with { NewPicture = true }, Frame60);
		}
		AssertThat(rules.HoldsCover).IsFalse();
		AssertThat(rules.CoverRanOut).IsFalse();
		AssertThat(rules.Shown).IsTrue();

		// It ends even when the driver never stops compiling, and at the usual time once it has stopped.
		rules.Step(Playing with { LoadHeld = true }, Frame60);
		For(rules, Playing with { Compiling = true }, Engine_ClassicWindow.CoverCompilingSeconds + 1.0);
		AssertThat(rules.HoldsCover).IsFalse();
		AssertThat(rules.CoverRanOut).IsTrue();
		AssertThat(rules.CompilingRanOut).IsTrue();
		rules.Step(Playing with { LoadHeld = true }, Frame60);
		For(rules, Playing with { Compiling = true }, 5.0);
		For(rules, Playing, Engine_ClassicWindow.CompilingLingerSeconds + Engine_ClassicWindow.CoverSeconds + 1.0);
		AssertThat(rules.HoldsCover).IsFalse();
		AssertThat(rules.CompilingRanOut).IsFalse();
	}

	[TestCase]
	public void TheLoadScreenNeverWaitsForEver()
	{
		var rules = new Engine_ClassicWindow();
		rules.Step(Playing with { LoadHeld = true }, Frame60);
		For(rules, Playing with { GuestHeld = true }, Engine_ClassicWindow.CoverSeconds + 1.0);
		AssertThat(rules.HoldsCover).IsFalse();
		AssertThat(rules.CoverRanOut).IsTrue();
		AssertThat(rules.Shown).IsFalse();

		// Nor when the game never says that it has loaded.
		rules.Step(Playing with { LoadHeld = true }, Frame60);
		AssertThat(rules.CoverRanOut).IsFalse();
		For(rules, Playing with { NewPicture = true, Loading = true }, Engine_ClassicWindow.CoverSeconds - 1.0);
		AssertThat(rules.HoldsCover).IsTrue();
		For(rules, Playing with { NewPicture = true, Loading = true }, 2.0);
		AssertThat(rules.HoldsCover).IsFalse();
		AssertThat(rules.CoverRanOut).IsTrue();
		AssertThat(rules.Shown).IsTrue();

		// Without a level, or with the screen split between two players, there is no picture to wait for.
		rules.Step(Playing with { LoadHeld = true }, Frame60);
		rules.Step(Playing with { HasWorld = false }, Frame60);
		AssertThat(rules.HoldsCover).IsFalse();
		rules.Step(Playing with { LoadHeld = true, Split = true }, Frame60);
		AssertThat(rules.HoldsCover).IsFalse();
	}
}
