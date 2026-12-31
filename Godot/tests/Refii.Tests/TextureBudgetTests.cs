using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GdUnit4;
using Godot;
using Refii.Core;
using Refii.Textures;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// The texture sizes for graphics cards with little memory: what each card gets, that nothing changes
/// on a large or unknown one, and that UI art and text are the same at every level.
/// </summary>
[TestSuite]
public sealed class TextureBudgetTests
{
	private static readonly TextureBudgetLevel[] Levels =
		{ TextureBudgetLevel.Full, TextureBudgetLevel.Medium, TextureBudgetLevel.Small };

	[AfterTest]
	public void Restore() => Engine_TextureBudget.SetForTests(null);

	[TestCase]
	public void TheCardChoosesTheLevel()
	{
		TextureBudgetLevel Auto(int card, bool hidden = false) => Engine_TextureBudget.Resolve("auto", card, hidden);
		foreach (int card in new[] { 0, -1, 7168, 8176, 8192, 12288, 24576 })
		{
			AssertThat(Auto(card)).IsEqual(TextureBudgetLevel.Full);
			AssertThat(Auto(card, hidden: true)).IsEqual(TextureBudgetLevel.Full);
		}

		foreach (int card in new[] { 2048, 3072, 4080, 4096 })
		{
			AssertThat(Auto(card)).IsEqual(TextureBudgetLevel.Small);
		}

		AssertThat(Auto(6144)).IsEqual(TextureBudgetLevel.Medium);
		// Behind the game's own picture nobody sees the scene, and the picture itself needs its room.
		AssertThat(Auto(6144, hidden: true)).IsEqual(TextureBudgetLevel.Small);
	}

	[TestCase]
	public void ThePlayersChoiceGoesBeforeTheCard()
	{
		foreach (int card in new[] { 0, 4096, 6144, 24576 })
		{
			AssertThat(Engine_TextureBudget.Resolve("full", card, true)).IsEqual(TextureBudgetLevel.Full);
			AssertThat(Engine_TextureBudget.Resolve("\"Medium\"", card, true)).IsEqual(TextureBudgetLevel.Medium);
			AssertThat(Engine_TextureBudget.Resolve(" small ", card, false)).IsEqual(TextureBudgetLevel.Small);
		}

		AssertThat(Engine_TextureBudget.Resolve(null, 4096, false)).IsEqual(TextureBudgetLevel.Small);
		AssertThat(Engine_TextureBudget.Resolve("tiny", 8192, false)).IsEqual(TextureBudgetLevel.Full);
	}

	[TestCase]
	public void NothingChangesUnderATest()
	{
		AssertThat(Engine_VideoMemory.Megabytes).IsEqual(0);
		Engine_TextureBudget.SetForTests(TextureBudgetLevel.Full);
		foreach (TexSemantic semantic in Enum.GetValues<TexSemantic>())
		{
			AssertThat(ReferenceEquals(Engine_TexSemantic.For(semantic),
				Engine_TexSemantic.For(semantic, TextureBudgetLevel.Full))).IsTrue();
		}
	}

	[TestCase]
	public void UiAndUnknownArtAreTheSameAtEveryLevel()
	{
		foreach (TexSemantic semantic in new[] { TexSemantic.Ui, TexSemantic.Unknown, TexSemantic.EnvironmentMap, TexSemantic.Orm })
		{
			foreach (TextureBudgetLevel level in Levels)
			{
				AssertThat(ReferenceEquals(Engine_TexSemantic.For(semantic, level),
					Engine_TexSemantic.For(semantic, TextureBudgetLevel.Full))).IsTrue();
				AssertThat(Engine_TextureBudget.LevelsToDrop(level, semantic, Image.Format.Dxt5, 4096, 4096, true)).IsEqual(0);
			}
		}
	}

	[TestCase]
	public void EachLevelEnlargesTheWorldLess()
	{
		int Edge(TexSemantic semantic, TextureBudgetLevel level, int source) =>
			source * Engine_TexSemantic.TargetScale(source, source, Engine_TexSemantic.For(semantic, level));
		foreach (TexSemantic semantic in new[] { TexSemantic.Albedo, TexSemantic.Normal, TexSemantic.SelfIllumination })
		{
			int[] At(TextureBudgetLevel level) => new[] { 64, 128, 256, 512, 1024 }.Select(s => Edge(semantic, level, s)).ToArray();
			AssertThat(string.Join(',', At(TextureBudgetLevel.Full))).IsEqual("64,512,512,1024,1024");
			AssertThat(string.Join(',', At(TextureBudgetLevel.Medium))).IsEqual("64,512,512,512,1024");
			AssertThat(string.Join(',', At(TextureBudgetLevel.Small))).IsEqual("64,128,256,512,1024");
		}

		AssertThat(Edge(TexSemantic.Specular, TextureBudgetLevel.Full, 256)).IsEqual(512);
		AssertThat(Edge(TexSemantic.Specular, TextureBudgetLevel.Medium, 256)).IsEqual(256);
		AssertThat(Edge(TexSemantic.Specular, TextureBudgetLevel.Small, 256)).IsEqual(256);
	}

	[TestCase]
	public void OnlyTheLightsMapsLoseTheirLargestLevelAndOnlyAtSmall()
	{
		int Drop(TextureBudgetLevel level, TexSemantic semantic, int width, int height, bool mips = true,
			Image.Format format = Image.Format.RgtcRg) =>
			Engine_TextureBudget.LevelsToDrop(level, semantic, format, width, height, mips);

		AssertThat(Drop(TextureBudgetLevel.Small, TexSemantic.Normal, 1024, 1024)).IsEqual(1);
		AssertThat(Drop(TextureBudgetLevel.Small, TexSemantic.Specular, 1024, 512, format: Image.Format.Dxt5)).IsEqual(1);
		// A mod's larger one comes down as far.
		AssertThat(Drop(TextureBudgetLevel.Small, TexSemantic.Normal, 4096, 4096)).IsEqual(3);
		AssertThat(Drop(TextureBudgetLevel.Small, TexSemantic.Normal, 512, 512)).IsEqual(0);

		// Colour never goes below what the game shipped.
		AssertThat(Drop(TextureBudgetLevel.Small, TexSemantic.Albedo, 1024, 1024, format: Image.Format.Dxt1)).IsEqual(0);
		AssertThat(Drop(TextureBudgetLevel.Small, TexSemantic.SelfIllumination, 1024, 1024, format: Image.Format.Dxt1)).IsEqual(0);
		// No smaller level there, not whole blocks, or a phone's converted format.
		AssertThat(Drop(TextureBudgetLevel.Small, TexSemantic.Normal, 1024, 1024, mips: false)).IsEqual(0);
		AssertThat(Drop(TextureBudgetLevel.Small, TexSemantic.Normal, 1024, 4)).IsEqual(0);
		AssertThat(Drop(TextureBudgetLevel.Small, TexSemantic.Normal, 1024, 1024, format: Image.Format.Rg8)).IsEqual(0);

		foreach (TextureBudgetLevel level in new[] { TextureBudgetLevel.Full, TextureBudgetLevel.Medium })
		{
			AssertThat(Drop(level, TexSemantic.Normal, 4096, 4096)).IsEqual(0);
			AssertThat(Drop(level, TexSemantic.Specular, 4096, 4096)).IsEqual(0);
		}
	}

	[TestCase]
	public void TheFarLandscapeAndTheKeptTexturesFollowTheLevel()
	{
		AssertThat(Engine_TextureBudget.FarPage(TextureBudgetLevel.Full, 5)).IsEqual(0);
		AssertThat(Engine_TextureBudget.FarPage(TextureBudgetLevel.Medium, 5)).IsEqual(0);
		AssertThat(Engine_TextureBudget.FarPage(TextureBudgetLevel.Small, 5)).IsEqual(1);
		AssertThat(Engine_TextureBudget.FarPage(TextureBudgetLevel.Small, 1)).IsEqual(0);

		AssertThat(Engine_TextureBudget.KeptBetweenLevelsMegabytes(TextureBudgetLevel.Full, 512)).IsEqual(512);
		AssertThat(Engine_TextureBudget.KeptBetweenLevelsMegabytes(TextureBudgetLevel.Full, 256)).IsEqual(256);
		AssertThat(Engine_TextureBudget.KeptBetweenLevelsMegabytes(TextureBudgetLevel.Medium, 512)).IsEqual(128);
		AssertThat(Engine_TextureBudget.KeptBetweenLevelsMegabytes(TextureBudgetLevel.Small, 512)).IsEqual(0);
	}

	[TestCase]
	public void TheMarkerOfAFinishedSweepStaysGoodAtFull()
	{
		AssertThat(Engine_TextureBudget.FingerprintPart(TextureBudgetLevel.Full)).IsEqual(string.Empty);
		AssertThat(Engine_TextureBudget.FingerprintPart(TextureBudgetLevel.Medium)).IsEqual(";size=medium");
		AssertThat(Engine_TextureBudget.FingerprintPart(TextureBudgetLevel.Small)).IsEqual(";size=small");
	}

	[TestCase]
	[RequireGodotRuntime]
	public void ASmallCardsNormalMapIsTheShippedOnesSecondLevel()
	{
		// BC5, a byte a pixel: each level filled with its own number.
		var chain = new List<byte>();
		int mips = 0;
		for (int edge = 1024; edge >= 1; edge /= 2, ++mips)
		{
			int blocks = Math.Max(1, edge / 4);
			chain.AddRange(Enumerable.Repeat((byte)(mips + 1), blocks * blocks * 16));
		}

		using Image whole = Image.CreateFromData(1024, 1024, true, Image.Format.RgtcRg, chain.ToArray());
		Engine_TextureBudget.SetForTests(TextureBudgetLevel.Full);
		AssertThat(ReferenceEquals(Engine_TextureBudget.Fit(whole, TexSemantic.Normal), whole)).IsTrue();

		Engine_TextureBudget.SetForTests(TextureBudgetLevel.Small);
		AssertThat(ReferenceEquals(Engine_TextureBudget.Fit(whole, TexSemantic.Ui), whole)).IsTrue();
		using Image small = Engine_TextureBudget.Fit(whole, TexSemantic.Normal);
		AssertThat(small.GetWidth()).IsEqual(512);
		AssertThat(small.GetHeight()).IsEqual(512);
		AssertThat(small.HasMipmaps()).IsTrue();
		AssertThat(small.GetFormat()).IsEqual(Image.Format.RgtcRg);
		byte[] bytes = small.GetData();
		AssertThat(bytes.Length).IsEqual(chain.Count - (1024 * 1024));
		AssertThat(bytes[0]).IsEqual((byte)2);
		AssertThat(bytes[^1]).IsEqual((byte)mips);
	}

	// ------------------------------------------------------------------ the card

	private static Engine_VideoMemory.Device Discrete(string name, int gigabytes) =>
		new(name, Engine_VideoMemory.DeviceKind.Discrete, (long)gigabytes << 30);

	[TestCase]
	public void TheCardIsTheOneGodotNames()
	{
		var chip = new Engine_VideoMemory.Device("Chip", Engine_VideoMemory.DeviceKind.Integrated, 512L << 20);
		var processor = new Engine_VideoMemory.Device("llvmpipe", Engine_VideoMemory.DeviceKind.Cpu, 32L << 30);
		Engine_VideoMemory.Device large = Discrete("Large", 8), small = Discrete("Small", 4);

		AssertThat(Engine_VideoMemory.Pick(new[] { large, small, processor }, "small ")!.Value.Name).IsEqual("Small");
		// One real card, named differently by the other graphics API.
		AssertThat(Engine_VideoMemory.Pick(new[] { processor, small }, "Small (TM)")!.Value.Name).IsEqual("Small");
		// Several and none of the name, or none at all: not known.
		AssertThat(Engine_VideoMemory.Pick(new[] { chip, large }, "Other") is null).IsTrue();
		AssertThat(Engine_VideoMemory.Pick(new[] { processor }, "llvmpipe") is null).IsTrue();
		AssertThat(Engine_VideoMemory.Pick(Array.Empty<Engine_VideoMemory.Device>(), "Large") is null).IsTrue();
	}

	[TestCase]
	public void AChipWithoutItsOwnMemoryIsJudgedByTheSystems()
	{
		const long Gigabyte = 1L << 30;
		var chip = new Engine_VideoMemory.Device("Chip", Engine_VideoMemory.DeviceKind.Integrated, 512L << 20);
		TextureBudgetLevel With(double gigabytes) => Engine_TextureBudget.Resolve(
			"auto", Engine_VideoMemory.UsableMegabytes(chip, (long)(gigabytes * Gigabyte)), false);

		// 512 MB are reserved: 16 GB, 12 GB and 8 GB of memory in all.
		AssertThat(With(14.5)).IsEqual(TextureBudgetLevel.Full);
		AssertThat(With(11.5)).IsEqual(TextureBudgetLevel.Medium);
		AssertThat(With(7.6)).IsEqual(TextureBudgetLevel.Small);
		AssertThat(With(0)).IsEqual(TextureBudgetLevel.Full);
		AssertThat(Engine_VideoMemory.UsableMegabytes(Discrete("Card", 4), 64 * Gigabyte)).IsEqual(4096);
		AssertThat(Engine_VideoMemory.UsableMegabytes(
			new("Other", Engine_VideoMemory.DeviceKind.Other, 4 * Gigabyte), 64 * Gigabyte)).IsEqual(0);
	}

	/// <summary>A Steam Deck has 16 GB, and its firmware reserves 1 GB or 4 GB of them: the same device either way.</summary>
	[TestCase]
	public void AHandheldIsJudgedByAllItsMemoryHoweverMuchIsReserved()
	{
		const long Megabyte = 1L << 20;
		int Usable(long heap, long system, long reserved = 0) => Engine_VideoMemory.UsableMegabytes(
			new("Deck", Engine_VideoMemory.DeviceKind.Integrated, heap * Megabyte), system * Megabyte, reserved * Megabyte);
		TextureBudgetLevel Level(int megabytes) => Engine_TextureBudget.Resolve("auto", megabytes, false);

		// The driver names the reserved piece alone.
		AssertThat(Usable(1024, 14848)).IsEqual(7936);
		AssertThat(Usable(4096, 11776)).IsEqual(7936);
		// Its heap has shared memory in it, and Linux tells the reserved piece.
		AssertThat(Usable(5632, 14848, 1024)).IsEqual(7936);
		AssertThat(Usable(6656, 11776, 4096)).IsEqual(7936);
		AssertThat(Level(7936)).IsEqual(TextureBudgetLevel.Full);

		// Half of 16 GB reserved, and more than the system keeps.
		AssertThat(Usable(8192, 7680)).IsEqual(8192);
		// 8 GB in all, the driver calls most of it the chip's own: not a card with 6 GB.
		AssertThat(Level(Usable(5800, 7780))).IsEqual(TextureBudgetLevel.Small);
		AssertThat(Level(Usable(2870, 7680, 512))).IsEqual(TextureBudgetLevel.Small);
	}

	/// <summary>A driver that calls half of the system's memory the chip's own reserves nothing: it is not added again.</summary>
	[TestCase]
	public void HalfOfTheSystemsMemoryIsNoReservedPiece()
	{
		const long Megabyte = 1L << 20;
		int Usable(long heap, long system) => Engine_VideoMemory.UsableMegabytes(
			new("Chip", Engine_VideoMemory.DeviceKind.Integrated, heap * Megabyte), system * Megabyte);

		foreach (int system in new[] { 7988, 11878, 15872 })
		{
			// Exactly half, a hair less and a hair more are the same chip.
			foreach (int heap in new[] { system / 2, (system / 2) - 8, (system / 2) + 8 })
			{
				AssertThat(Usable(heap, system)).OverrideFailureMessage($"{heap} of {system}").IsBetween(system / 2, (system / 2) + 8);
			}
		}
		AssertThat(Engine_TextureBudget.Resolve("auto", Usable(3994, 7988), false)).IsEqual(TextureBudgetLevel.Small);
		AssertThat(Engine_TextureBudget.Resolve("auto", Usable(5939, 11878), false)).IsEqual(TextureBudgetLevel.Medium);
	}

	[TestCase]
	public void WhatIsFreeIsReadByItsLayout()
	{
		var memory = new byte[520];
		var budget = new byte[272];
		void Heap(int index, long size, uint flags, long allowed, long used)
		{
			BinaryPrimitives.WriteInt64LittleEndian(memory.AsSpan(264 + (index * 16)), size << 20);
			BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(272 + (index * 16)), flags);
			BinaryPrimitives.WriteInt64LittleEndian(budget.AsSpan(16 + (index * 8)), allowed << 20);
			BinaryPrimitives.WriteInt64LittleEndian(budget.AsSpan(144 + (index * 8)), used << 20);
		}

		BinaryPrimitives.WriteInt32LittleEndian(memory.AsSpan(260), 3);
		Heap(0, 256, 1, 200, 10);
		Heap(1, 32768, 0, 30000, 500);
		Heap(2, 8192, 1, 7000, 5000);
		(int, int)? card = Engine_VideoMemory.ParseBudget(budget, memory, Engine_VideoMemory.DeviceKind.Discrete);
		AssertThat(card!.Value).IsEqual((7000, 5000));
		// A chip without its own memory may use every heap.
		AssertThat(Engine_VideoMemory.ParseBudget(budget, memory, Engine_VideoMemory.DeviceKind.Integrated)!.Value).IsEqual((37200, 5510));
		AssertThat(Engine_VideoMemory.ParseBudget(new byte[272], memory, Engine_VideoMemory.DeviceKind.Discrete) is null).IsTrue();

		AssertThat(Engine_VideoMemory.FreeMegabytes(card, 0)!.Value).IsEqual(2000);
		AssertThat(Engine_VideoMemory.FreeMegabytes(card, 6144)!.Value).IsEqual(6144 - 500 - 5000);
		AssertThat(Engine_VideoMemory.FreeMegabytes(card, 4096)!.Value).IsEqual(0); // tried out, and full
		AssertThat(Engine_VideoMemory.FreeMegabytes(null, 4096) is null).IsTrue();
	}

	[TestCase]
	public void VulkansAnswerIsReadByItsLayout()
	{
		var properties = new byte[1024];
		BinaryPrimitives.WriteInt32LittleEndian(properties.AsSpan(16), 2);
		Encoding.UTF8.GetBytes("Some Card 4 GB").CopyTo(properties, 20);

		var memory = new byte[1024];
		void Heap(int index, long size, uint flags)
		{
			BinaryPrimitives.WriteInt64LittleEndian(memory.AsSpan(264 + (index * 16)), size);
			BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(272 + (index * 16)), flags);
		}

		BinaryPrimitives.WriteInt32LittleEndian(memory.AsSpan(260), 3);
		Heap(0, 256L << 20, 1); // the window the processor sees
		Heap(1, 32L << 30, 0); // the system's memory
		Heap(2, 4L << 30, 1);
		Heap(3, 64L << 30, 1); // behind the count

		Engine_VideoMemory.Device device = Engine_VideoMemory.Parse(properties, memory);
		AssertThat(device.Name).IsEqual("Some Card 4 GB");
		AssertThat(device.Kind == Engine_VideoMemory.DeviceKind.Discrete).IsTrue();
		AssertThat(device.LocalBytes).IsEqual(4L << 30);
	}
}
