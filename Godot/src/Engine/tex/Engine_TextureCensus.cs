using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Godot;
using Refii.Core;

namespace Refii.Textures;

/// <summary>What a texture in graphics memory belongs to.</summary>
public enum TextureOwner
{
	/// <summary>A material's map from the game's files (<see cref="Engine_TexLibrary"/>).</summary>
	Library = 0,

	/// <summary>Menus, HUD and pages.</summary>
	Ui,

	/// <summary>The ground: its layers, masks, heights and shading.</summary>
	Terrain,

	/// <summary>The far landscape's pages.</summary>
	Landscape,

	/// <summary>Baked shadows and light.</summary>
	Atlases,

	/// <summary>What is put together from several maps: heroes, clothes, packed surface maps.</summary>
	Composites,

	/// <summary>Uploaded by our code, and nobody said for what.</summary>
	Other,
}

/// <summary>
/// Which part of the game holds how much texture memory, as one line for the log at a change of level. Whoever
/// makes a texture says whose it is; nothing is counted until the line is asked for.
/// </summary>
/// <remarks>
/// Textures are held weakly. Godot keeps the managed object of a texture for as long as the texture lives, so what
/// is found here is what is on the card. What Godot makes itself (screen buffers, shadow maps, fonts) is only
/// known as the difference to Godot's own count.
/// </remarks>
public static class Engine_TextureCensus
{
	/// <summary>The owner, and the size of a texture that is not an <see cref="ImageTexture"/>, which knows its own.</summary>
	private sealed record Item(TextureOwner Owner, long Bytes);

	private static readonly ConditionalWeakTable<Texture, Item> Items = new();

	/// <summary>States whose <paramref name="texture"/> is; hands it back.</summary>
	/// <param name="owner">What it belongs to.</param>
	/// <param name="texture">The texture; null is nothing.</param>
	/// <param name="bytes">Its size, for a texture in layers or with depth.</param>
	[return: NotNullIfNotNull(nameof(texture))]
	public static T? Note<T>(TextureOwner owner, T? texture, long bytes = 0) where T : Texture
	{
		if (texture is not null)
		{
			Items.AddOrUpdate(texture, new Item(owner, bytes));
		}
		return texture;
	}

	/// <summary>The bytes of each owner's textures that live now, by the number of the owner.</summary>
	internal static long[] Count()
	{
		var bytes = new long[Enum.GetValues<TextureOwner>().Length];
		foreach ((ImageTexture texture, long size) in Engine_TextureUpload.Uploaded())
		{
			bytes[(int)(Items.TryGetValue(texture, out Item? item) ? item.Owner : TextureOwner.Other)] += size;
		}
		foreach ((Texture texture, Item item) in Items)
		{
			if (item.Bytes > 0 && GodotObject.IsInstanceValid(texture))
			{
				bytes[(int)item.Owner] += item.Bytes;
			}
		}
		return bytes;
	}

	/// <summary>The line. Pure.</summary>
	/// <param name="bytes">Each owner's, as <see cref="Count"/> gives them.</param>
	/// <param name="total">All texture memory by Godot's count.</param>
	internal static string Line(IReadOnlyList<long> bytes, long total)
	{
		var parts = new List<string>();
		long named = 0;
		foreach (TextureOwner owner in Enum.GetValues<TextureOwner>())
		{
			named += bytes[(int)owner];
			parts.Add($"{owner.ToString().ToLowerInvariant()} {bytes[(int)owner] >> 20}");
		}
		return $"[tex] texture memory at the end of the level, MB: {string.Join(", ", parts)}; " +
			$"Godot's own (screen, shadows, fonts) {(total - named) >> 20}; all {total >> 20}";
	}

	/// <summary>Writes the line; called when a level is left, before anything of it goes.</summary>
	public static void Report()
	{
		if (!Engine_AppRoot.IsTestHost)
		{
			GD.Print(Line(Count(), (long)Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed)));
		}
	}
}
