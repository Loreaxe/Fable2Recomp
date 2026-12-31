using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using Godot;

namespace Refii.Textures;

/// <summary>
/// Classic Emulated: while the game's own picture covers the window, Godot's scene behind it is not drawn, but
/// its textures would still fill the graphics memory. Here they are held at <see cref="SmallEdge"/> pixels
/// instead, and come back in full, in place, as soon as Godot draws the scene or a menu shows a model.
/// </summary>
/// <remarks>
/// A texture keeps its object and RID the whole time; only its image changes, as when an enlarged version lands
/// (<see cref="Engine_TexLibrary"/>). So no material, mesh or node knows of it, and a scene shown at once is
/// there at once, soft until the textures have arrived.
///
/// Only the maps of model materials take part. A colour map with an alpha does not: cut-out shadows are drawn
/// from it, and Godot keeps a shadow map until something in it moves.
///
/// Without the classic window <see cref="On"/> is false and nothing here does anything.
/// </remarks>
public static class Engine_SceneTextureRest
{
	/// <summary>refii.toml: hold the hidden scene's textures small in Classic Emulated. On by default.</summary>
	public const string Key = "classic_window_rest_textures";

	/// <summary>The longer edge a resting texture keeps.</summary>
	public const int SmallEdge = 64;

	/// <summary>A texture below this many bytes is left alone.</summary>
	public const long LeastBytes = 32 * 1024;

	/// <summary>The most one frame uploads when textures come back.</summary>
	private const long FrameBytes = 16L * 1024 * 1024;

	/// <summary>The most that waits between the readers and the upload.</summary>
	private const long WaitingBytes = 96L * 1024 * 1024;

	/// <summary>The longest one frame spends on making textures small.</summary>
	private const double SweepMilliseconds = 1.0;

	/// <summary>So many textures are listed before the freed ones are looked for.</summary>
	private const int TidyLeast = 4096;

	/// <summary>A texture's full image, and what to do once it is uploaded.</summary>
	internal readonly record struct Full(Image Image, Action? Uploaded);

	/// <summary>A texture's small image, as bytes: a few KB kept for as long as the texture lives.</summary>
	internal sealed record SmallImage(byte[] Data, int Width, int Height, Image.Format Format)
	{
		public Image Make() => Image.CreateFromData(Width, Height, true, Format, Data);
	}

	private sealed class Record
	{
		public required WeakReference<ImageTexture> Texture { get; init; }
		public required SmallImage Small;
		public required Func<Full?> Load { get; init; }
		public required Action<long> Sized { get; init; }
		public required int Order { get; init; }
		public bool IsSmall;
		public bool Kept;      // on a menu's model: never small again
		public bool Queued;
		public int Version;    // counts the images written from outside
		public long FullBytes;
	}

	private static readonly object Gate = new();
	private static readonly List<Record> Records = new();
	private static readonly ConditionalWeakTable<ImageTexture, Record> ByTexture = new();
	private static readonly PriorityQueue<Record, int> Wanted = new();
	private static readonly ConcurrentQueue<(Record Record, int Version, Full Full, long Bytes)> Arrived = new();

	private static bool _on;
	private static bool _resting;
	private static int _readers;
	private static int _reading;
	private static long _waiting;
	private static int _sweepAt = -1;
	private static int _swept;
	private static long _sweptBytes;
	private static long _backFrom;
	private static int _back;
	private static long _backBytes;
	private static int _failed;
	private static int _tidyAt = TidyLeast;

	/// <summary>This session has a classic window and holds its hidden scene's textures small.</summary>
	public static bool On => _on;

	/// <summary>The scene is hidden now: new textures of it are uploaded small, and the others made small.</summary>
	public static bool Resting => _on && _resting;

	/// <summary>
	/// The mip level a texture keeps, or 0 where it stays whole. Each step must halve both sides exactly and
	/// leave whole 4x4 blocks, so the rest of the chain is the chain of the smaller texture. Pure.
	/// </summary>
	public static int SmallLevel(int width, int height, bool mipmaps)
	{
		int level = 0;
		while (mipmaps && Math.Max(width, height) > SmallEdge && width % 8 == 0 && height % 8 == 0)
		{
			width /= 2;
			height /= 2;
			level++;
		}
		return level;
	}

	/// <summary>Whether a texture of this kind may rest. Pure.</summary>
	public static bool Eligible(TexSemantic semantic, bool hasAlpha) => semantic switch
	{
		TexSemantic.Albedo => !hasAlpha,
		TexSemantic.Normal or TexSemantic.Specular or TexSemantic.SelfIllumination or TexSemantic.Orm => true,
		_ => false,
	};

	/// <summary>Which comes back first: what a menu shows, then colour, then the bumps, then the rest. Pure.</summary>
	public static int OrderOf(TexSemantic semantic) => semantic switch
	{
		TexSemantic.Albedo => 1,
		TexSemantic.Normal => 2,
		_ => 3,
	};

	/// <summary>Called once, when the classic window exists. Not on Direct3D 12, which may not replace a live texture.</summary>
	public static void Begin(bool setting, bool d3D12)
	{
		_on = setting && !d3D12;
		_resting = _on;
		if (_on)
		{
			GD.Print($"[classic-window] textures of Godot's hidden scene are held at {SmallEdge} px until Godot draws it");
		}
	}

	/// <summary>States whether the scene stays hidden (<see cref="Refii.ClassicWindow.Engine_SceneRest"/>). Main thread, any frame.</summary>
	public static void Turn(bool resting)
	{
		if (!_on || resting == _resting)
		{
			return;
		}

		lock (Gate)
		{
			_resting = resting;
			if (resting)
			{
				foreach ((Record record, _) in Wanted.UnorderedItems)
				{
					record.Queued = false;
				}
				Wanted.Clear();
				foreach (Record record in Records)
				{
					if (record.Kept && record.IsSmall)
					{
						WantLocked(record);
					}
				}
				_backFrom = 0;
				_sweepAt = 0;
				return;
			}

			_sweepAt = -1;
			_backFrom = Stopwatch.GetTimestamp();
			_back = _failed = 0;
			_backBytes = 0;
			foreach (Record record in Records)
			{
				if (record.IsSmall)
				{
					WantLocked(record);
				}
			}
		}
	}

	/// <summary>The small image of <paramref name="full"/>, or null where it does not take part.</summary>
	internal static SmallImage? SmallOf(Image? full, TexSemantic semantic, bool hasAlpha)
	{
		if (!_on || full is null || full.IsEmpty() || !Eligible(semantic, hasAlpha) || full.GetDataSize() < LeastBytes)
		{
			return null;
		}

		int level = SmallLevel(full.GetWidth(), full.GetHeight(), full.HasMipmaps());
		if (level == 0)
		{
			return null;
		}

		int offset = (int)full.GetMipmapOffset(level);
		using var bytes = new Engine_ImageBytes(full);
		return new SmallImage(bytes.Span[offset..].ToArray(), full.GetWidth() >> level, full.GetHeight() >> level, full.GetFormat());
	}

	/// <summary>
	/// Takes a texture in that was just made. <paramref name="sized"/> hears, on the main thread, how many bytes it
	/// holds from now on; <paramref name="load"/> reads the full image again, on any thread. Neither may hold the
	/// texture, or it would never be freed.
	/// </summary>
	internal static void Track(
		ImageTexture texture, SmallImage small, bool isSmall, long fullBytes, TexSemantic semantic,
		Func<Full?> load, Action<long> sized)
	{
		var record = new Record
		{
			Texture = new WeakReference<ImageTexture>(texture),
			Small = small,
			Load = load,
			Sized = sized,
			Order = OrderOf(semantic),
			IsSmall = isSmall,
			FullBytes = fullBytes,
		};
		lock (Gate)
		{
			if (Records.Count >= _tidyAt)
			{
				Records.RemoveAll(static old => !old.Texture.TryGetTarget(out _));
				_tidyAt = Math.Max(TidyLeast, Records.Count * 2);
				_sweepAt = _sweepAt < 0 ? -1 : 0;
			}
			Records.Add(record);
			ByTexture.AddOrUpdate(texture, record);
			// The scene was shown, or hidden, between the choice of the image and now.
			if (isSmall && !_resting)
			{
				WantLocked(record);
			}
			else if (!isSmall && _resting && _sweepAt < 0)
			{
				_sweepAt = 0;
			}
		}
	}

	/// <summary>Whether <paramref name="texture"/> holds its small image now.</summary>
	public static bool IsSmall(ImageTexture? texture)
	{
		if (!_on || texture is null)
		{
			return false;
		}
		lock (Gate)
		{
			return ByTexture.TryGetValue(texture, out Record? record) && record.IsSmall;
		}
	}

	/// <summary>A menu shows <paramref name="texture"/> on a model: it comes back now, before all others, and stays.</summary>
	public static void Keep(Texture2D? texture)
	{
		if (!_on || texture is not ImageTexture image)
		{
			return;
		}
		lock (Gate)
		{
			if (!ByTexture.TryGetValue(image, out Record? record) || record.Kept)
			{
				return;
			}
			record.Kept = true;
			if (record.IsSmall)
			{
				record.Queued = false; // again, at the front; the second reader finds nothing left to do
				WantLocked(record);
			}
		}
	}

	/// <summary>Somebody else wrote <paramref name="image"/> into the texture (an enlarged version, a mod's file).</summary>
	/// <returns>Whether the texture is known here, or nothing is to be done.</returns>
	internal static bool Uploaded(ImageTexture texture, Image image, TexSemantic semantic, bool hasAlpha)
	{
		if (!_on)
		{
			return true;
		}
		lock (Gate)
		{
			if (!ByTexture.TryGetValue(texture, out Record? record))
			{
				return false;
			}
			record.Version++;
			record.IsSmall = false;
			record.Queued = false;
			record.FullBytes = image.GetDataSize();
			if (SmallOf(image, semantic, hasAlpha) is { } small)
			{
				record.Small = small;
				_sweepAt = _resting ? 0 : -1;
			}
			else
			{
				ByTexture.Remove(texture);
				Records.Remove(record);
			}
			return true;
		}
	}

	/// <summary>The full image of a texture that may be small now, for a reader of its pixels; null when unknown here.</summary>
	internal static Image? FullImage(Texture2D texture)
	{
		if (!_on || texture is not ImageTexture image)
		{
			return null;
		}
		Record? record;
		lock (Gate)
		{
			if (!ByTexture.TryGetValue(image, out record))
			{
				return null;
			}
		}
		return record.Load()?.Image;
	}

	/// <summary>Uploads what came back and makes the next few small. Main thread, once a frame.</summary>
	public static void Pump()
	{
		if (!_on)
		{
			return;
		}
		long uploaded = 0;
		while (uploaded < FrameBytes && Arrived.TryDequeue(out (Record Record, int Version, Full Full, long Bytes) next))
		{
			lock (Gate)
			{
				_waiting -= next.Bytes;
				Monitor.PulseAll(Gate);
			}
			uploaded += Take(next.Record, next.Version, next.Full);
		}
		Sweep();
		Report();
	}

	private static long Take(Record record, int version, Full full)
	{
		ImageTexture? texture;
		bool wanted;
		lock (Gate)
		{
			wanted = record.Version == version && record.IsSmall && (!_resting || record.Kept);
			record.Queued &= !(record.Version == version);
			texture = record.Texture.TryGetTarget(out ImageTexture? alive) && GodotObject.IsInstanceValid(alive) ? alive : null;
			if (wanted && texture is not null)
			{
				record.IsSmall = false;
			}
		}
		if (!wanted || texture is null)
		{
			full.Image.Dispose();
			return 0;
		}

		long bytes = full.Image.GetDataSize();
		Engine_TextureUpload.SetImage(texture, full.Image, world: true);
		Engine_TextureUpload.RetireTransientImage(full.Image);
		record.FullBytes = bytes;
		record.Sized(bytes);
		full.Uploaded?.Invoke();
		_back++;
		_backBytes += bytes;
		return bytes;
	}

	private static void Sweep()
	{
		if (_sweepAt < 0)
		{
			return;
		}
		long until = Stopwatch.GetTimestamp() + (long)(SweepMilliseconds * Stopwatch.Frequency / 1000.0);
		while (Stopwatch.GetTimestamp() < until)
		{
			Record record;
			ImageTexture? texture;
			SmallImage small;
			lock (Gate)
			{
				if (_sweepAt < 0)
				{
					return;
				}
				if (_sweepAt >= Records.Count)
				{
					_sweepAt = -1;
					if (_swept > 0)
					{
						GD.Print($"[classic-window] the hidden scene rests: {_swept:N0} texture(s) made small, {_sweptBytes / 1048576.0:0} MB less");
						_swept = 0;
						_sweptBytes = 0;
					}
					return;
				}
				record = Records[_sweepAt];
				if (!record.Texture.TryGetTarget(out texture) || !GodotObject.IsInstanceValid(texture))
				{
					Records[_sweepAt] = Records[^1];
					Records.RemoveAt(Records.Count - 1);
					continue;
				}
				_sweepAt++;
				if (record.IsSmall || record.Kept)
				{
					continue;
				}
				record.IsSmall = true;
				small = record.Small;
			}

			Image image = small.Make();
			Engine_TextureUpload.SetImage(texture, image, world: true);
			Engine_TextureUpload.RetireTransientImage(image);
			record.Sized(small.Data.Length);
			_swept++;
			_sweptBytes += record.FullBytes - small.Data.Length;
		}
	}

	/// <summary>One line when the last texture of a scene that is shown again is back.</summary>
	private static void Report()
	{
		if (_backFrom == 0)
		{
			return;
		}
		lock (Gate)
		{
			if (Wanted.Count > 0 || _reading > 0 || !Arrived.IsEmpty)
			{
				return;
			}
		}
		if (_back + _failed > 0)
		{
			GD.Print($"[classic-window] Godot's scene is shown: {_back:N0} texture(s), {_backBytes / 1048576.0:0} MB, " +
				$"back in {Stopwatch.GetElapsedTime(_backFrom).TotalSeconds:0.0} s" + (_failed > 0 ? $", {_failed:N0} could not be read" : string.Empty));
		}
		_backFrom = 0;
	}

	private static void WantLocked(Record record)
	{
		if (record.Queued)
		{
			return;
		}
		record.Queued = true;
		Wanted.Enqueue(record, record.Kept ? 0 : record.Order);
		if (_readers < Engine_TexSettings.Workers)
		{
			_readers++;
			new Thread(Read) { IsBackground = true, Name = "refii-tex-back" }.Start();
		}
	}

	/// <summary>Reads full images until none is wanted, then ends.</summary>
	private static void Read()
	{
		while (true)
		{
			Record record;
			int version;
			lock (Gate)
			{
				while (_waiting > WaitingBytes)
				{
					Monitor.Wait(Gate);
				}
				if (!Wanted.TryDequeue(out Record? next, out _))
				{
					_readers--;
					return;
				}
				record = next;
				version = record.Version;
				if (!record.IsSmall || !record.Texture.TryGetTarget(out _))
				{
					record.Queued = false;
					continue;
				}
				_reading++;
			}

			Full? full = null;
			try
			{
				full = record.Load();
			}
			catch (Exception e)
			{
				GD.PushWarning($"[classic-window] a texture did not come back: {e.Message}");
			}

			lock (Gate)
			{
				_reading--;
				if (full is { } read)
				{
					long bytes = read.Image.GetDataSize();
					_waiting += bytes;
					Arrived.Enqueue((record, version, read, bytes));
				}
				else
				{
					record.Queued = false; // small for now; the next time the scene is shown it is tried again
					_failed++;
				}
			}
		}
	}

	/// <summary>The textures known here that still live, and how many of them are small.</summary>
	internal static (int Known, int Small) Counts()
	{
		lock (Gate)
		{
			int known = 0;
			int small = 0;
			foreach (Record record in Records)
			{
				if (record.Texture.TryGetTarget(out _))
				{
					known++;
					small += record.IsSmall ? 1 : 0;
				}
			}
			return (known, small);
		}
	}

	/// <summary>Ends the session's part: whatever is small comes back, and nothing is made small any more.</summary>
	public static void End() => Turn(false);

	internal static void ResetForTest()
	{
		lock (Gate)
		{
			_on = _resting = false;
			_sweepAt = -1;
			_backFrom = 0;
			_waiting = 0;
			Records.Clear();
			ByTexture.Clear();
			Wanted.Clear();
			while (Arrived.TryDequeue(out _))
			{
			}
			Monitor.PulseAll(Gate);
		}
	}
}
