using System;
using System.Collections.Generic;
using Godot;
using Refii.ClassicWindow;
using Refii.Core;

namespace Refii.Textures;

/// <summary>How large the world's textures may get; each step needs less graphics memory than the one before.</summary>
public enum TextureBudgetLevel
{
	/// <summary>Everything as it always was.</summary>
	Full = 0,

	/// <summary>World textures are enlarged to at most 512, and specular maps not at all.</summary>
	Medium = 1,

	/// <summary>
	/// World textures as shipped. Normal and specular maps give up what is above 512, and the far
	/// landscape its finest page.
	/// </summary>
	Small = 2,
}

/// <summary>
/// The texture sizes for graphics cards with little memory. The card's size chooses
/// (<see cref="Engine_VideoMemory"/>) unless the player does (<see cref="Key"/>).
/// </summary>
/// <remarks>
/// ONLY THE WORLD. The menus, the HUD and every text keep their size at each level: they are looked
/// at from close by, and are a small part of the whole.
///
/// The order is by what is missed least. First what we add ourselves by enlarging, beginning with
/// the specular map; then the finest level of the shipped maps that only steer the light, and of the
/// landscape beyond the level's edge. Shipped colour is never made smaller.
///
/// Nothing here goes into the disk cache: the scale is part of an enlarged texture's key, and
/// <see cref="Fit"/> runs behind the cache. So a change of level never leaves a wrong entry.
/// </remarks>
public static class Engine_TextureBudget
{
	/// <summary>The setting: "auto", "full", "medium" or "small".</summary>
	public const string Key = "texture_size";

	/// <summary>Up to this many MiB a card is small: the 4 GB ones.</summary>
	public const int SmallCardMegabytes = 4608;

	/// <summary>Up to this many MiB a card is medium: the 6 GB ones. From 8 GB on nothing changes.</summary>
	public const int MediumCardMegabytes = 6656;

	/// <summary>The largest edge an enlarged world texture may have at <see cref="TextureBudgetLevel.Medium"/>.</summary>
	public const int MediumEnhancedEdge = 512;

	/// <summary>The largest edge of a normal or specular map at <see cref="TextureBudgetLevel.Small"/>.</summary>
	public const int SmallDetailEdge = 512;

	private static readonly object Gate = new();
	private static TextureBudgetLevel? _current;

	/// <summary>The level of this session. Fixed once read, so that one level never mixes two.</summary>
	public static TextureBudgetLevel Current
	{
		get
		{
			lock (Gate)
			{
				return _current ??= Read();
			}
		}
	}

	/// <summary>Reads the setting again at the next use.</summary>
	public static void Invalidate()
	{
		lock (Gate)
		{
			_current = null;
		}
	}

	/// <summary>Sets the level for a test; null reads it again.</summary>
	internal static void SetForTests(TextureBudgetLevel? level)
	{
		lock (Gate)
		{
			_current = level;
		}
	}

	/// <summary>
	/// The level for a setting and a card. While the game draws its own picture, Godot's scene stays
	/// loaded behind it, so a medium card gets the small textures then. Pure.
	/// </summary>
	/// <param name="setting">The value of <see cref="Key"/>; anything unknown counts as "auto".</param>
	/// <param name="cardMegabytes"><see cref="Engine_VideoMemory.Megabytes"/>; 0 is not known.</param>
	/// <param name="sceneHidden">Whether the game's own picture covers Godot's scene.</param>
	public static TextureBudgetLevel Resolve(string? setting, int cardMegabytes, bool sceneHidden) =>
		(setting ?? string.Empty).Trim().Trim('"').ToLowerInvariant() switch
		{
			"full" => TextureBudgetLevel.Full,
			"medium" => TextureBudgetLevel.Medium,
			"small" => TextureBudgetLevel.Small,
			_ when cardMegabytes is <= 0 or > MediumCardMegabytes => TextureBudgetLevel.Full,
			_ when cardMegabytes <= SmallCardMegabytes || sceneHidden => TextureBudgetLevel.Small,
			_ => TextureBudgetLevel.Medium,
		};

	/// <summary>
	/// How many MiB of the last level's textures stay for the next one, where the config names no
	/// number: never more than <paramref name="usual"/>. Pure.
	/// </summary>
	public static int KeptBetweenLevelsMegabytes(TextureBudgetLevel level, int usual) => level switch
	{
		TextureBudgetLevel.Small => 0,
		TextureBudgetLevel.Medium => Math.Min(usual, 128),
		_ => usual,
	};

	/// <summary>Which of a far landscape's colour pages to draw, 0 being the finest. Pure.</summary>
	public static int FarPage(TextureBudgetLevel level, int pages) =>
		level == TextureBudgetLevel.Small && pages > 1 ? 1 : 0;

	/// <summary>
	/// How many of its largest mip levels an image of this kind goes without. Only block-compressed
	/// images: a phone's converted ones have a rule of their own. Pure.
	/// </summary>
	public static int LevelsToDrop(
		TextureBudgetLevel level, TexSemantic semantic, Image.Format format, int width, int height, bool mipmaps)
	{
		if (level != TextureBudgetLevel.Small || !mipmaps ||
			semantic is not (TexSemantic.Normal or TexSemantic.Specular) ||
			format is not (Image.Format.Dxt1 or Image.Format.Dxt3 or Image.Format.Dxt5 or Image.Format.RgtcRg))
		{
			return 0;
		}

		int drop = 0;
		// A size that does not halve into whole 4x4 blocks stays: its smaller level could not be a first one.
		while (Math.Max(width, height) > SmallDetailEdge && width % 8 == 0 && height % 8 == 0)
		{
			width /= 2;
			height /= 2;
			++drop;
		}

		return drop;
	}

	/// <summary>
	/// The image as this session uploads it: <paramref name="image"/> itself, or a new one without its
	/// largest levels, which the caller owns. The disk cache and the maps worked out from an image keep
	/// the whole one.
	/// </summary>
	public static Image Fit(Image image, TexSemantic semantic)
	{
		TextureBudgetLevel level = Current;
		if (level != TextureBudgetLevel.Small || image.IsEmpty())
		{
			return image;
		}

		int drop = LevelsToDrop(level, semantic, image.GetFormat(), image.GetWidth(), image.GetHeight(), image.HasMipmaps());
		return drop == 0 ? image : Engine_TexturePrepare.WithoutTopMips(image, drop) ?? image;
	}

	/// <summary>What the marker of a finished sweep of the world's textures says about the level: nothing at Full, as before.</summary>
	public static string FingerprintPart(TextureBudgetLevel level) =>
		level == TextureBudgetLevel.Full ? string.Empty : $";size={level.ToString().ToLowerInvariant()}";

	/// <summary>One line for the log: the card, the setting and what came of them.</summary>
	public static void Report()
	{
		if (Engine_AppRoot.IsTestHost)
		{
			return;
		}

		int card = Engine_VideoMemory.Megabytes;
		GD.Print($"[tex] card memory {(card > 0 ? $"{card} MiB" : "not known")}, {Key}={Setting()}: " +
			$"{Current.ToString().ToLowerInvariant()} world textures");
	}

	/// <summary>The setting, or <c>REFII_TEXTURE_SIZE</c> in its place for one session.</summary>
	private static string Setting() => Setting(Engine_RefiiConfig.Read(out _));

	private static string Setting(IReadOnlyDictionary<string, string> values) =>
		System.Environment.GetEnvironmentVariable("REFII_TEXTURE_SIZE") is { Length: > 0 } asked
			? asked
			: Engine_RefiiConfig.String(values, Key, "auto");

	private static TextureBudgetLevel Read()
	{
		try
		{
			IReadOnlyDictionary<string, string> values = Engine_RefiiConfig.Read(out _);
			bool sceneHidden = Engine_ClassicWindow.Enabled(
				Engine_RefiiConfig.Bool(values, Engine_ClassicWindow.Key, false), Engine_Title.Active);
			return Resolve(Setting(values), Engine_VideoMemory.Megabytes, sceneHidden);
		}
		catch (Exception)
		{
			return TextureBudgetLevel.Full;
		}
	}
}
