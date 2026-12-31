namespace Refii.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using GdUnit4;
using Godot;
using Refii.ClassicWindow;
using Refii.Core;
using Refii.Textures;
using static GdUnit4.Assertions;

/// <summary>Classic Emulated: the textures of Godot's hidden scene are small, and come back when it is drawn.</summary>
[TestSuite]
public class ClassicSceneRestTests
{
	private const double Step = 0.05;

	private static readonly Engine_SceneRest.Frame Picture = new(
		Active: true, HasWorld: true, Covered: false, Shown: true, TwoPlayers: false);

	private static bool For(Engine_SceneRest rules, Engine_SceneRest.Frame frame, double seconds)
	{
		for (int i = (int)Math.Round(seconds / Step); i > 0; i--)
		{
			rules.Step(frame, Step);
		}
		return rules.Resting;
	}

	[BeforeTest]
	public void Before() => Engine_SceneTextureRest.ResetForTest();

	[AfterTest]
	public void After()
	{
		Engine_SceneTextureRest.ResetForTest();
		Engine_TexLibrary.Clear();
	}

	[TestCase]
	public void ItRestsFromTheStartAndThroughLoads()
	{
		var rules = new Engine_SceneRest();
		AssertThat(For(rules, Picture with { HasWorld = false, Shown = false }, 5)).IsTrue();
		AssertThat(For(rules, Picture with { Covered = true, Shown = false }, 60)).IsTrue();
		AssertThat(For(rules, Picture, 1)).IsTrue();
		// A frame or two between the load screen and the picture is no reason to read everything back.
		AssertThat(For(rules, Picture with { Shown = false }, 0.1)).IsTrue();
		AssertThat(For(rules, Picture, 1)).IsTrue();
	}

	[TestCase]
	public void ItEndsWhereGodotDrawsTheScene()
	{
		// The fallback without pictures, photo mode and Decorate: a level, no cover, no picture.
		var rules = new Engine_SceneRest();
		AssertThat(For(rules, Picture with { Shown = false }, 0.5)).IsFalse();

		// Two players at this machine, before the screen splits; and a driver that did not start.
		AssertThat(new Engine_SceneRest().Step(Picture with { TwoPlayers = true }, Step)).IsFalse();
		AssertThat(new Engine_SceneRest().Step(Picture with { Active = false, HasWorld = false, Shown = false }, Step)).IsFalse();
	}

	[TestCase]
	public void ItBeginsAgainOnlyOnceThePictureStands()
	{
		var rules = new Engine_SceneRest();
		For(rules, Picture with { Shown = false }, 1);
		AssertThat(For(rules, Picture, Engine_SceneRest.SettleSeconds - 1)).IsFalse();
		AssertThat(For(rules, Picture with { Shown = false }, 1)).IsFalse();
		AssertThat(For(rules, Picture, Engine_SceneRest.SettleSeconds - 1)).IsFalse();
		AssertThat(For(rules, Picture, 2)).IsTrue();

		// One long frame does not count for its whole length.
		For(rules, Picture with { TwoPlayers = true }, 1);
		AssertThat(rules.Step(Picture, 60.0)).IsFalse();

		// A load screen alone does not begin it: the driver may have stopped for good.
		AssertThat(For(rules, Picture with { Covered = true, Shown = false }, 60)).IsFalse();
	}

	[TestCase]
	public void OnlyWholeStepsOfTheChainAreTaken()
	{
		AssertThat(Engine_SceneTextureRest.SmallLevel(1024, 1024, true)).IsEqual(4);
		AssertThat(Engine_SceneTextureRest.SmallLevel(512, 256, true)).IsEqual(3);
		AssertThat(Engine_SceneTextureRest.SmallLevel(1024, 32, true)).IsEqual(3); // 128x4: no lower than one block
		AssertThat(Engine_SceneTextureRest.SmallLevel(300, 200, true)).IsEqual(0);
		AssertThat(Engine_SceneTextureRest.SmallLevel(64, 64, true)).IsEqual(0);
		AssertThat(Engine_SceneTextureRest.SmallLevel(1024, 1024, false)).IsEqual(0);
	}

	[TestCase]
	public void OnlyMaterialMapsRestAndNoCutOut()
	{
		foreach (TexSemantic semantic in Enum.GetValues<TexSemantic>())
		{
			bool material = semantic is TexSemantic.Albedo or TexSemantic.Normal or TexSemantic.Specular or
				TexSemantic.SelfIllumination or TexSemantic.Orm;
			AssertThat(Engine_SceneTextureRest.Eligible(semantic, false)).OverrideFailureMessage($"{semantic}").IsEqual(material);
		}
		AssertThat(Engine_SceneTextureRest.Eligible(TexSemantic.Albedo, true)).IsFalse();
		AssertThat(Engine_SceneTextureRest.Eligible(TexSemantic.Specular, true)).IsTrue();
	}

	private static Image Gradient(int width, int height)
	{
		var pixels = new byte[width * height * 4];
		for (int at = 0; at < pixels.Length; at += 4)
		{
			int x = at / 4 % width;
			int y = at / 4 / width;
			(pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) =
				((byte)(x * 255 / width), (byte)(y * 255 / height), (byte)(x ^ y), 255);
		}
		return Image.CreateFromData(width, height, false, Image.Format.Rgba8, pixels);
	}

	/// <summary>The small image is the end of the full one's chain, in the formats the library uploads.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void TheSmallImageIsTheEndOfTheChain()
	{
		Engine_SceneTextureRest.Begin(true, d3D12: false);
		foreach ((int width, int height) in new[] { (512, 512), (1024, 256), (256, 1024), (1024, 32) })
		{
			foreach (string kind in new[] { "rgba", "colour", "normal" })
			{
				using Image full = Gradient(width, height);
				full.GenerateMipmaps();
				if (kind != "rgba")
				{
					AssertThat(Engine_TexImage.CompressBlocks(full, isNormalMap: kind == "normal")).IsTrue();
				}
				if (full.GetDataSize() < Engine_SceneTextureRest.LeastBytes)
				{
					continue;
				}
				string what = $"{width}x{height} {kind}";
				Engine_SceneTextureRest.SmallImage small = Engine_SceneTextureRest.SmallOf(full, TexSemantic.Normal, false)!;
				int level = Engine_SceneTextureRest.SmallLevel(width, height, true);
				using Image made = small.Make();
				AssertThat(made.IsEmpty()).OverrideFailureMessage(what).IsFalse();
				AssertThat(made.GetSize()).OverrideFailureMessage(what).IsEqual(new Vector2I(width >> level, height >> level));
				AssertThat(made.GetFormat()).IsEqual(full.GetFormat());
				AssertThat(made.HasMipmaps()).IsTrue();
				AssertThat(made.GetMipmapCount()).OverrideFailureMessage(what).IsEqual(full.GetMipmapCount() - level);
				AssertThat(made.GetData().AsSpan().SequenceEqual(full.GetData().AsSpan((int)full.GetMipmapOffset(level))))
					.OverrideFailureMessage(what).IsTrue();
			}
		}
	}

	private static byte[]? _file;

	/// <summary>A 256x256 colour texture in the game's own format.</summary>
	private static byte[]? Read(string path)
	{
		if (!path.StartsWith("art/", StringComparison.Ordinal))
		{
			return null;
		}
		if (_file is null)
		{
			using Image image = Gradient(256, 256);
			bool written = Engine_TexWriter.TryWrite(
				image.GetData(), 256, 256, TexSurfaceFormat.Bc1, out byte[] file, out string error);
			AssertThat(written).OverrideFailureMessage("not written: " + error).IsTrue();
			_file = file;
		}
		return _file;
	}

	private static ImageTexture Get(string path, TexSemantic semantic = TexSemantic.Albedo) =>
		(ImageTexture)Engine_TexLibrary.Get(path, semantic, Read, out _)!;

	/// <summary>Frames until <paramref name="done"/>; fails after ten seconds.</summary>
	private static void Until(Func<bool> done, string what)
	{
		var clock = Stopwatch.StartNew();
		while (!done())
		{
			AssertThat(clock.Elapsed.TotalSeconds < 10).OverrideFailureMessage(what).IsTrue();
			Engine_SceneTextureRest.Pump();
			Thread.Sleep(1);
		}
	}

	[TestCase]
	[RequireGodotRuntime]
	public void OtherModesKeepTheirTexturesWhole()
	{
		Engine_SceneTextureRest.Begin(false, d3D12: false);
		int width = Get("art/plain.tex").GetWidth();
		AssertThat(width >= 256).IsTrue();
		Engine_SceneTextureRest.Turn(true);
		Engine_SceneTextureRest.Pump();
		AssertThat(Engine_SceneTextureRest.On).IsFalse();
		AssertThat(Get("art/plain.tex").GetWidth()).IsEqual(width);
		AssertThat(Engine_SceneTextureRest.Counts()).IsEqual((0, 0));

		Engine_SceneTextureRest.Begin(true, d3D12: true);
		AssertThat(Engine_SceneTextureRest.On).IsFalse();
	}

	/// <summary>Small from its making, whole again while the scene is shown, small once more: always the same texture.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void ATextureGoesAndComesBackInPlace()
	{
		byte[] whole = Get("art/a.tex").GetImage().GetData();
		int width = Get("art/a.tex").GetWidth();
		Engine_TexLibrary.Clear();

		Engine_SceneTextureRest.Begin(true, d3D12: false);
		var all = new List<ImageTexture>();
		for (int i = 0; i < 40; i++)
		{
			all.Add(Get($"art/a{i}.tex", i % 2 == 0 ? TexSemantic.Albedo : TexSemantic.Specular));
		}
		Rid rid = all[0].GetRid();
		AssertThat(all.All(texture => texture.GetWidth() == Engine_SceneTextureRest.SmallEdge)).IsTrue();
		AssertThat(Engine_SceneTextureRest.Counts()).IsEqual((40, 40));

		Engine_SceneTextureRest.Turn(false);
		Until(() => Engine_SceneTextureRest.Counts().Small == 0, "they did not come back");
		AssertThat(all.All(texture => texture.GetWidth() >= 256)).IsTrue();
		AssertThat(all[0].GetWidth()).IsEqual(width);
		// Read again rather than back from the texture: the headless renderer keeps a texture's first image.
		using Image again = Engine_SceneTextureRest.FullImage(all[0])!;
		AssertThat(again.GetData().AsSpan().SequenceEqual(whole)).IsTrue();
		AssertThat(all[0].GetRid() == rid).IsTrue();
		AssertThat(ReferenceEquals(Get("art/a0.tex"), all[0])).IsTrue();

		Engine_SceneTextureRest.Turn(true);
		Until(() => Engine_SceneTextureRest.Counts().Small == 40, "they were not made small again");
		AssertThat(all.All(texture => texture.GetWidth() == Engine_SceneTextureRest.SmallEdge)).IsTrue();

		// The library has let go of them, as at a change of level: who still holds one gets it back too.
		Engine_TexLibrary.Clear();
		Engine_SceneTextureRest.Turn(false);
		Until(() => all.All(texture => texture.GetWidth() == width), "the dropped ones did not come back");
	}

	[TestCase]
	[RequireGodotRuntime]
	public void WhatAMenuShowsComesBackAloneAndStays()
	{
		Engine_SceneTextureRest.Begin(true, d3D12: false);
		ImageTexture shown = Get("art/shown.tex");
		ImageTexture hidden = Get("art/hidden.tex");
		Engine_SceneTextureRest.Keep(shown);
		Until(() => shown.GetWidth() >= 256, "the menu's texture did not come back");
		AssertThat(hidden.GetWidth()).IsEqual(Engine_SceneTextureRest.SmallEdge);

		Engine_SceneTextureRest.Turn(false);
		Until(() => hidden.GetWidth() >= 256, "the other did not come back");
		Engine_SceneTextureRest.Turn(true);
		Until(() => hidden.GetWidth() == Engine_SceneTextureRest.SmallEdge, "the other was not made small");
		AssertThat(shown.GetWidth() >= 256).IsTrue();
	}

	/// <summary>Hidden again before all are read: what arrives late is thrown away.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void ALateImageIsNotUploaded()
	{
		Engine_SceneTextureRest.Begin(true, d3D12: false);
		var all = Enumerable.Range(0, 20).Select(i => Get($"art/late{i}.tex")).ToList();
		Engine_SceneTextureRest.Turn(false);
		Thread.Sleep(20);
		Engine_SceneTextureRest.Turn(true);
		for (int i = 0; i < 200; i++)
		{
			Engine_SceneTextureRest.Pump();
			Thread.Sleep(1);
		}
		AssertThat(all.All(texture => texture.GetWidth() == Engine_SceneTextureRest.SmallEdge)).IsTrue();
		Engine_SceneTextureRest.Turn(false);
		Until(() => all.All(texture => texture.GetWidth() >= 256), "they did not come back after the change of mind");
	}

	[TestCase]
	[RequireGodotRuntime]
	public void AModsFileReplacesARestingTexture()
	{
		Engine_SceneTextureRest.Begin(true, d3D12: false);
		ImageTexture texture = Get("art/mod.tex");
		AssertThat(Engine_TexLibrary.Refresh(new[] { "art/mod.tex" }).Count).IsEqual(1);
		AssertThat(Engine_SceneTextureRest.IsSmall(texture)).IsFalse();
		Until(() => texture.GetWidth() == Engine_SceneTextureRest.SmallEdge, "the new file did not rest");
		Engine_SceneTextureRest.Turn(false);
		Until(() => texture.GetWidth() >= 256, "the new file did not come back");
	}

	// ---------------------------------------------------------------- only where needed

	[TestCase]
	public void OnlyASmallKnownCardRestsOnItsOwn()
	{
		foreach (int card in new[] { 2048, 4096, 6144 })
		{
			AssertThat(Engine_SceneTextureRest.Rests("auto", card)).IsTrue();
			AssertThat(Engine_SceneTextureRest.Rests(null, card)).IsTrue();
			AssertThat(Engine_SceneTextureRest.Rests("off", card)).IsFalse();
			AssertThat(Engine_SceneTextureRest.Rests("false", card)).IsFalse();
		}
		foreach (int card in new[] { 0, 7168, 8176, 8192, 24576 })
		{
			AssertThat(Engine_SceneTextureRest.Rests("auto", card)).IsFalse();
			AssertThat(Engine_SceneTextureRest.Rests("\"on\"", card)).IsTrue();
			AssertThat(Engine_SceneTextureRest.Rests("true", card)).IsTrue();
		}
	}

	/// <summary>The photo's shutter asks this: at once elsewhere, and here only once everything is back.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void TheShutterWaitsForTheTextures()
	{
		AssertThat(Engine_SceneTextureRest.Settled).IsTrue();
		Engine_SceneTextureRest.Begin(true, d3D12: false);
		var all = Enumerable.Range(0, 12).Select(i => Get($"art/photo{i}.tex")).ToList();
		AssertThat(Engine_SceneTextureRest.Settled).IsFalse(); // still hidden
		Engine_SceneTextureRest.Turn(false);
		AssertThat(Engine_SceneTextureRest.Settled).IsFalse();
		Until(() => Engine_SceneTextureRest.Settled, "it never settled");
		AssertThat(all.All(texture => texture.GetWidth() >= 256)).IsTrue();
	}

	/// <summary>Leaving the game reads no textures back and asks the driver nothing; a session that goes on without the window does.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void NothingComesBackWhenTheGameEnds()
	{
		foreach (bool ends in new[] { true, false })
		{
			Engine_SceneTextureRest.ResetForTest();
			Engine_TexLibrary.Clear();
			Engine_SceneTextureRest.Begin(true, d3D12: false);
			var all = Enumerable.Range(0, 12).Select(i => Get($"art/end{i}.tex")).ToList();
			int looks = 0;
			Engine_SceneTextureRest.Room = _ =>
			{
				Interlocked.Increment(ref looks);
				return long.MaxValue / 2;
			};
			Engine_SceneTextureRest.End(processEnds: ends);
			for (int i = 0; i < 300; i++)
			{
				Engine_SceneTextureRest.Pump();
				Thread.Sleep(1);
			}
			AssertThat(Volatile.Read(ref looks)).IsEqual(ends ? 0 : 1);
			AssertThat(all.Count(texture => texture.GetWidth() >= 256)).IsEqual(ends ? 0 : 12);
		}
	}

	// ---------------------------------------------------------------- old levels

	private static int Library() => Engine_TexLibrary.LiveCount;

	/// <summary>What is kept of old levels is counted by what it returns to, not by the few KB it holds now.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void KeptTexturesCountWithTheirFullSize()
	{
		Engine_TexLibrary.Clear();
		long full = Get("art/size.tex").GetImage().GetDataSize();
		Engine_TexLibrary.Clear();

		Engine_SceneTextureRest.Begin(true, d3D12: false);
		for (int level = 0; level < 4; level++)
		{
			for (int i = 0; i < 40; i++)
			{
				AssertThat(Get($"art/level{level}_{i}.tex").GetWidth()).IsEqual(Engine_SceneTextureRest.SmallEdge);
			}
			Engine_TexLibrary.TrimToBudget(full * 20);
			AssertThat(Library()).IsEqual(20);
		}

		// Whole, then small again: the same count.
		Engine_SceneTextureRest.Turn(false);
		Until(() => Engine_SceneTextureRest.Settled, "they did not come back");
		Engine_TexLibrary.TrimToBudget(full * 20);
		AssertThat(Library()).IsEqual(20);
		Engine_SceneTextureRest.Turn(true);
		Until(() => Engine_SceneTextureRest.Counts().Small == Engine_SceneTextureRest.Counts().Known, "they did not rest");
		Engine_TexLibrary.TrimToBudget(full * 5);
		AssertThat(Library()).IsEqual(5);
	}

	[TestCase]
	[RequireGodotRuntime]
	public void ALevelChangeLetsGoOfTexturesThatRest()
	{
		Get("art/kept.tex");
		Refii.Core.Engine_LevelCaches.ReleaseRegion(lowRamClear: false);
		AssertThat(Library()).IsEqual(1); // as without the classic window

		Engine_TexLibrary.Clear();
		Engine_SceneTextureRest.Begin(true, d3D12: false);
		Get("art/old.tex");
		Refii.Core.Engine_LevelCaches.ReleaseRegion(lowRamClear: false);
		AssertThat(Library()).IsEqual(0);
	}

	// ---------------------------------------------------------------- the card's room

	/// <summary>On a card with little memory a normal map returns to the size it had, not to the file's.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void TheBudgetHoldsWhenATextureReturns()
	{
		using Image image = Gradient(1024, 1024);
		image.GenerateMipmaps();
		AssertThat(Engine_TexWriter.TryWrite(
			image.GetData(), 1024, 1024, TexSurfaceFormat.Bc1, out byte[] file, out string error)).OverrideFailureMessage("not written: " + error).IsTrue();
		ImageTexture Large(string path) => (ImageTexture)Engine_TexLibrary.Get(path, TexSemantic.Specular, _ => file, out _)!;
		try
		{
			Engine_TextureBudget.SetForTests(TextureBudgetLevel.Small);
			int without = Large("art/large.tex").GetWidth();
			AssertThat(without).IsEqual(Engine_TextureBudget.SmallDetailEdge);
			Engine_TexLibrary.Clear();

			Engine_SceneTextureRest.Begin(true, d3D12: false);
			ImageTexture texture = Large("art/large.tex");
			AssertThat(texture.GetWidth()).IsEqual(Engine_SceneTextureRest.SmallEdge);
			Engine_SceneTextureRest.Turn(false);
			Until(() => Engine_SceneTextureRest.Settled, "it did not come back");
			AssertThat(texture.GetWidth()).IsEqual(without);
		}
		finally
		{
			Engine_TextureBudget.SetForTests(null);
		}
	}

	/// <summary>The fallback on a full card: what does not fit stays small, colour comes first, nothing new is whole.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void AFullCardKeepsSmallTextures()
	{
		Engine_SceneTextureRest.Begin(true, d3D12: false);
		var bumps = Enumerable.Range(0, 10).Select(i => Get($"art/s{i}.tex", TexSemantic.Specular)).ToList();
		var colours = Enumerable.Range(0, 10).Select(i => Get($"art/c{i}.tex")).ToList();
		using Image one = Engine_SceneTextureRest.FullImage(colours[0])!;
		long room = one.GetDataSize() * 5;
		Engine_SceneTextureRest.Room = _ => room;
		Engine_SceneTextureRest.Turn(false);
		Until(() => Engine_SceneTextureRest.Settled, "it never settled");
		AssertThat(colours.Count(texture => texture.GetWidth() >= 256)).IsEqual(5);
		AssertThat(bumps.All(texture => texture.GetWidth() == Engine_SceneTextureRest.SmallEdge)).IsTrue();
		AssertThat(Engine_SceneTextureRest.CardIsFull).IsTrue();
		AssertThat(Get("art/new.tex").GetWidth()).IsEqual(Engine_SceneTextureRest.SmallEdge);

		// Nothing at all on a card without any room.
		Engine_SceneTextureRest.Turn(true);
		Until(() => Engine_SceneTextureRest.Counts().Small == 21, "they did not rest");
		AssertThat(Engine_SceneTextureRest.CardIsFull).IsFalse();
		Engine_SceneTextureRest.Room = _ => 0;
		Engine_SceneTextureRest.Turn(false);
		Until(() => Engine_SceneTextureRest.Settled, "it never settled");
		AssertThat(Engine_SceneTextureRest.Counts().Small).IsEqual(21);
	}

	[TestCase]
	public void TheRoomIsWhatIsFreeOrWhatTheSizeLeaves()
	{
		AssertThat(Engine_CardMemoryFigures.Room(1000, 4096, 1500)!.Value).IsEqual(744);
		AssertThat(Engine_CardMemoryFigures.Room(100, 4096, 0)!.Value).IsEqual(0);
		// The driver does not tell: 4096 less the desktop, the emulated graphics, Godot's own and a spare.
		AssertThat(Engine_CardMemoryFigures.Room(null, 4096, 1500)!.Value).IsEqual(4096 - 500 - 1279 - 1500 - 256);
		AssertThat(Engine_CardMemoryFigures.Room(null, 4096, 3000)!.Value).IsEqual(0);
		AssertThat(Engine_CardMemoryFigures.Room(null, 0, 3000) is null).IsTrue();
	}

	/// <summary>A driver that fails leaves the card's size to go by, where that is known.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void ADriverThatFailsLeavesTheCardsSize()
	{
		static (int, int)? Fails() => throw new InvalidOperationException("no answer");
		AssertThat(Engine_VideoMemory.RoomBytes(Fails, 0, 4096, 1500L << 20)!.Value).IsEqual((4096L - 500 - 1279 - 1500 - 256) << 20);
		AssertThat(Engine_VideoMemory.RoomBytes(Fails, 0, 4096, 3000L << 20)!.Value).IsEqual(0L);
		AssertThat(Engine_VideoMemory.RoomBytes(Fails, 0, 0, 0) is null).IsTrue();
		AssertThat(Engine_VideoMemory.RoomBytes(() => (7000, 5000), 0, 0, 0)!.Value).IsEqual((2000L - 256) << 20);
	}

	/// <summary>Where nothing is known of the card, the limit is one for all textures: looking again grants no more.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void TheLimitOfAnUnknownCardIsNotGrantedAgain()
	{
		Engine_SceneTextureRest.Begin(true, d3D12: false);
		var all = Enumerable.Range(0, 20).Select(i => Get($"art/u{i}.tex")).ToList();
		using Image one = Engine_SceneTextureRest.FullImage(all[0])!;
		Engine_SceneTextureRest.UnknownRoomBytes = one.GetDataSize() * 5;
		int looks = 0;
		Engine_SceneTextureRest.Room = _ =>
		{
			Interlocked.Increment(ref looks);
			return null;
		};
		Engine_SceneTextureRest.LookAgainSeconds = 0.05;
		Engine_SceneTextureRest.Turn(false);
		Until(() => Volatile.Read(ref looks) >= 6 && Engine_SceneTextureRest.Settled, "it was not looked at again");
		AssertThat(all.Count(texture => texture.GetWidth() >= 256)).IsEqual(5);
		AssertThat(Engine_SceneTextureRest.CardIsFull).IsTrue();
	}

	private static long _roomNow;

	/// <summary>Ten textures on a card with room for five of them, shown and settled.</summary>
	private static (List<ImageTexture> Textures, long Size) ShownOnAFullCard()
	{
		Engine_SceneTextureRest.Begin(true, d3D12: false);
		var all = Enumerable.Range(0, 10).Select(i => Get($"art/before{i}.tex")).ToList();
		using Image one = Engine_SceneTextureRest.FullImage(all[0])!;
		long size = one.GetDataSize();
		Volatile.Write(ref _roomNow, size * 5);
		Engine_SceneTextureRest.Room = _ => Volatile.Read(ref _roomNow);
		Engine_SceneTextureRest.Turn(false);
		Until(() => Engine_SceneTextureRest.Settled, "it never settled");
		AssertThat(Engine_SceneTextureRest.CardIsFull).IsTrue();
		// No look by the clock from here on: what comes back does so because it was asked for.
		Volatile.Write(ref _roomNow, 0);
		Engine_SceneTextureRest.LookAgainSeconds = 1000;
		return (all, size);
	}

	/// <summary>Two players, or the fallback: a new level is judged by the room it has, not by what the last one left.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void ALevelChangeWhileShownLooksAtTheRoomAgain()
	{
		(List<ImageTexture> before, long size) = ShownOnAFullCard();
		Volatile.Write(ref _roomNow, size * 1000);
		Refii.Core.Engine_LevelCaches.ReleaseRegion(lowRamClear: false);
		AssertThat(Engine_SceneTextureRest.Settled).IsFalse();
		var next = Enumerable.Range(0, 10).Select(i => Get($"art/after{i}.tex")).ToList();
		var clock = Stopwatch.StartNew();
		Until(() => next.All(texture => texture.GetWidth() >= 256), "the new level stayed small");
		AssertThat(clock.Elapsed.TotalSeconds < 3).IsTrue();
		GC.KeepAlive(before);
	}

	/// <summary>The old textures leave the card some time after the change: until then it is looked at often.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void ALevelChangeWhileShownWaitsForTheOldTexturesToGo()
	{
		(List<ImageTexture> before, long size) = ShownOnAFullCard();
		Engine_SceneTextureRest.LevelChanged();
		var next = Enumerable.Range(0, 10).Select(i => Get($"art/after{i}.tex")).ToList();
		Until(() => Engine_SceneTextureRest.Settled, "it never settled");
		AssertThat(next.All(texture => texture.GetWidth() == Engine_SceneTextureRest.SmallEdge)).IsTrue();
		Volatile.Write(ref _roomNow, size * 1000);
		var clock = Stopwatch.StartNew();
		Until(() => next.All(texture => texture.GetWidth() >= 256), "the new level stayed small");
		AssertThat(clock.Elapsed.TotalSeconds < 3).IsTrue();
		GC.KeepAlive(before);
	}

	/// <summary>The shutter does not trust a look from before: with textures held back it waits for a new one.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void ThePhotoWaitsForAFreshLook()
	{
		(List<ImageTexture> all, long size) = ShownOnAFullCard();
		Volatile.Write(ref _roomNow, size * 1000);
		AssertThat(Engine_SceneTextureRest.Settled).IsTrue(); // by what was known
		Engine_SceneTextureRest.LookBeforePhoto();
		AssertThat(all.All(texture => texture.GetWidth() >= 256)).IsFalse();
		AssertThat(Engine_SceneTextureRest.Settled).IsFalse();
		Until(() => Engine_SceneTextureRest.Settled, "it never settled");
		AssertThat(all.All(texture => texture.GetWidth() >= 256)).IsTrue();

		// All are back: the next photo has nothing to wait for.
		Engine_SceneTextureRest.LookBeforePhoto();
		AssertThat(Engine_SceneTextureRest.Settled).IsTrue();
	}

	private sealed class SlowEnhancer : ITexUpscaler
	{
		public string Id => "slow" + System.Environment.ProcessId;

		public bool TryUpscale(Image source, TexFilterClass filter, int scale, out Image? result)
		{
			Thread.Sleep(50);
			result = (Image)source.Duplicate();
			result.Resize(source.GetWidth() * scale, source.GetHeight() * scale, Image.Interpolation.Nearest);
			return true;
		}
	}

	/// <summary>The textures are back before their enhanced versions are made: the shutter can tell.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void TheShutterKnowsOfEnhancedVersionsOnTheirWay()
	{
		Engine_TextureBudget.SetForTests(TextureBudgetLevel.Full);
		Engine_TexEnhance.Register(new SlowEnhancer());
		Engine_TexEnhance.SetEnabled(true);
		try
		{
			Engine_SceneTextureRest.Begin(true, d3D12: false);
			var all = Enumerable.Range(0, 12).Select(i => Get($"art/enhanced{i}.tex")).ToList();
			Engine_SceneTextureRest.Turn(false);
			Until(() => Engine_SceneTextureRest.Settled, "it never settled");
			AssertThat(all.All(texture => texture.GetWidth() > 256)).IsFalse();
			AssertThat(Engine_TexLibrary.Enhancing).IsTrue();
			var clock = Stopwatch.StartNew();
			while (Engine_TexLibrary.Enhancing && clock.Elapsed.TotalSeconds < 20)
			{
				Engine_TexLibrary.Pump();
				Thread.Sleep(1);
			}
			AssertThat(all.All(texture => texture.GetWidth() > 256)).IsTrue();
		}
		finally
		{
			Engine_TexEnhance.SetEnabled(false);
			Engine_TexEnhance.Register(null);
			Engine_TextureBudget.SetForTests(null);
		}
	}

	// ---------------------------------------------------------------- the frame's share

	/// <summary>A slow frame takes one texture and no more; without a limit all go.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void TheReturnIsSpreadByTimeAndBySize()
	{
		Engine_SceneTextureRest.Begin(true, d3D12: false);
		var all = Enumerable.Range(0, 10).Select(i => Get($"art/t{i}.tex")).ToList();
		using Image one = Engine_SceneTextureRest.FullImage(all[0])!;
		long size = one.GetDataSize();
		int Whole() => all.Count(texture => texture.GetWidth() >= 256);
		Engine_SceneTextureRest.Turn(false);
		Thread.Sleep(500); // read by now, and nothing uploaded
		AssertThat(Whole()).IsEqual(0);

		AssertThat(Engine_SceneTextureRest.Pump(long.MaxValue, until: 0)).IsEqual(size); // no time left
		AssertThat(Whole()).IsEqual(1);
		AssertThat(Engine_SceneTextureRest.Pump(size * 3, long.MaxValue)).IsEqual(size * 3);
		AssertThat(Whole()).IsEqual(4);
		Until(() => Whole() == 10, "the rest did not come");
	}

	[TestCase]
	public void TheLibrarysOwnUploadsKeepHalfOfTheFrame()
	{
		AssertThat(Engine_TexLibrary.FrameShare(100, 40, completionsWait: false)).IsEqual((100L, 40L));
		AssertThat(Engine_TexLibrary.FrameShare(100, 40, completionsWait: true)).IsEqual((50L, 20L));
	}

	// ---------------------------------------------------------------- the driver's texture cache

	[TestCase]
	public void ASmallCardGetsASmallerDriverCacheUnlessThePlayerSetOne()
	{
		static string Args(int card, string config = "", string variable = "") => string.Join(' ',
			Engine_ClassicWindow.CacheArguments(Engine_GuestSettings.Parse(config), name => name == variable ? "1024" : null, card));
		const string Small = "--gpu.xenos.texture_cache_memory_limit_soft=256 --gpu.xenos.texture_cache_memory_limit_hard=512";

		AssertThat(Args(4096)).IsEqual(Small);
		foreach (int card in new[] { 0, 6144, 8192 })
		{
			AssertThat(Args(card)).IsEqual(string.Empty);
		}
		// Our shipped config file names the usual values itself, and a neighbour or a comment is no limit.
		AssertThat(Args(4096, "texture_cache_memory_limit_soft = 384\ntexture_cache_memory_limit_hard = 768 # MB\n")).IsEqual(Small);
		AssertThat(Args(4096, "[gpu.xenos]\ntexture_cache_memory_limit_soft_lifetime = 30\n# texture_cache_memory_limit_soft = 1\n")).IsEqual(Small);
		AssertThat(Args(4096, "[other]\ntexture_cache_memory_limit_soft = 1024\n")).IsEqual(Small);
		AssertThat(Args(4096, variable: "REX_GPU_DRIVER")).IsEqual(Small);

		foreach (string own in new[]
		{
			"texture_cache_memory_limit_hard = 1024",
			"\"texture_cache_memory_limit_hard\" = 1024",
			"gpu.xenos.texture_cache_memory_limit_soft = 384",
			"gpu . xenos . 'texture_cache_memory_limit_soft' = 384",
			"\"gpu.xenos.texture_cache_memory_limit_soft\" = 384",
			"xenos.texture_cache_memory_limit_hard = 600",
			"[gpu.xenos]\ntexture_cache_memory_limit_soft = 1024\ntexture_cache_memory_limit_hard = 2048",
			"a = \"[x]\"\r\n[ gpu . \"xenos\" ] # mine\r\n  'texture_cache_memory_limit_hard' = 2048\r\n",
			"[gpu]\ndriver = \"any\"\nxenos.texture_cache_memory_limit_hard = 2048",
			"[gpu]\nxenos = { vsync = true, texture_cache_memory_limit_hard = 2048 }",
			"gpu = { xenos = { texture_cache_memory_limit_soft = 1024 } }",
			"[xenos]\ntexture_cache_memory_limit_soft = 1024",
			"list = [ 1, \"]\", # ]\n 2 ]\ntext = \"\"\"\n[no]\n\"\"\"\ngpu.xenos.texture_cache_memory_limit_soft = 1024",
		})
		{
			AssertThat(Args(4096, own)).OverrideFailureMessage(own).IsEqual(string.Empty);
		}
		AssertThat(Args(4096, variable: "REX_GPU_XENOS_TEXTURE_CACHE_MEMORY_LIMIT_HARD")).IsEqual(string.Empty);
	}

	/// <summary>The config file as it ships and as the launcher writes it, read the way the runtime reads it.</summary>
	[TestCase]
	public void TheGuestsSettingsAreReadUnderTheirFullNames()
	{
		Dictionary<string, string> read = Engine_GuestSettings.Parse(
			"plain = 3\npath = 'C:\\new'\nsaid = \"a \\\"b\\\" # c\"\n[a.b]\nc = true # yes\nd.e = \"f\"\n[[many]]\nc = 1\n[g]\nh = 2\nbroken\ni = 4");
		AssertThat(string.Join('|', read.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value}")))
			.IsEqual("a.b.c=true|a.b.d.e=f|g.h=2|g.i=4|path=C:\\new|plain=3|said=a \"b\" # c");
	}

	// ---------------------------------------------------------------- the line by owner

	[TestCase]
	[RequireGodotRuntime]
	public void TheLogSplitsTextureMemoryByOwner()
	{
		long[] before = Engine_TextureCensus.Count();
		ImageTexture texture = Get("art/census.tex");
		using Image image = Gradient(64, 64);
		ImageTexture page = Engine_TextureCensus.Note(TextureOwner.Landscape, Engine_TextureUpload.CreateTexture(image))!;
		using var layers = new Texture2DArray();
		Engine_TextureCensus.Note(TextureOwner.Terrain, layers, 1000);
		long[] after = Engine_TextureCensus.Count();
		AssertThat(after[(int)TextureOwner.Library] - before[(int)TextureOwner.Library]).IsEqual(texture.GetImage().GetDataSize());
		AssertThat(after[(int)TextureOwner.Landscape] - before[(int)TextureOwner.Landscape]).IsEqual(64L * 64 * 4);
		AssertThat(after[(int)TextureOwner.Terrain] - before[(int)TextureOwner.Terrain]).IsEqual(1000L);
		GC.KeepAlive(page);

		const long Mb = 1L << 20;
		AssertThat(Engine_TextureCensus.Line(new[] { 900 * Mb, 300 * Mb, 80 * Mb, 60 * Mb, 50 * Mb, 40 * Mb, 10 * Mb }, 2000 * Mb)).IsEqual(
			"[tex] texture memory at the end of the level, MB: library 900, ui 300, terrain 80, landscape 60, atlases 50, " +
			"composites 40, other 10; Godot's own (screen, shadows, fonts) 560; all 2000");
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void MakeAndDrop()
	{
		for (int i = 0; i < 8; i++)
		{
			Get($"art/gone{i}.tex");
		}
		Engine_TexLibrary.Clear();
	}

	/// <summary>Resting holds no texture: one that nobody uses any more is freed.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void ItKeepsNoTextureAlive()
	{
		Engine_SceneTextureRest.Begin(true, d3D12: false);
		MakeAndDrop();
		for (int i = 0; i < 20 && Engine_SceneTextureRest.Counts().Known > 0; i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}
		AssertThat(Engine_SceneTextureRest.Counts().Known).IsEqual(0);
	}
}
