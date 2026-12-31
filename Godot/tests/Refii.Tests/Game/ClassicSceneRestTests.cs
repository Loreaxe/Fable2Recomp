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
