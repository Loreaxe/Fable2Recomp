using System;
using System.Runtime.InteropServices;

namespace Refii.Host;

/// <summary>The classic window's exports: the guest's own finished pictures (src/hostcore/src/classic_window_exports.cpp).</summary>
public static partial class HostBridge
{
	[DllImport(Library)]
	private static extern void RefiiHostWantGuestPicture(int wanted);

	[DllImport(Library)]
	private static extern unsafe uint RefiiHostTakeGuestPicture(byte* output, uint capacity, out uint width, out uint height);

	[DllImport(Library)]
	private static extern void RefiiHostGuestPictureCounts(out uint frames, out uint incomplete, out uint failed);

	[DllImport(Library)]
	private static extern void RefiiHostGuestPipelineProgress(out uint stored, out uint pending);

	[DllImport(Library)]
	private static extern int RefiiHostGuestGpuState();

	[DllImport(Library)]
	private static extern int RefiiHostGuestGpuRefused();

	/// <summary>
	/// Whether the guest draws through a graphics driver this session: false when it did not load, null while the boot
	/// has not got there or the bridge is not up. A bridge from before the export has the driver, or did not start.
	/// </summary>
	public static bool? GuestGpu()
	{
		if (TryGetAbiVersion() is null)
		{
			return null;
		}
		try
		{
			int state = RefiiHostGuestGpuState();
			return state < 0 ? null : state != 0;
		}
		catch (EntryPointNotFoundException)
		{
			return true;
		}
	}

	/// <summary>
	/// Why <see cref="GuestGpu"/> said false: true when the driver is there and cannot use this graphics card,
	/// false when it did not load.
	/// </summary>
	public static bool GuestGpuRefusedCard()
	{
		try
		{
			return RefiiHostGuestGpuRefused() != 0;
		}
		catch (EntryPointNotFoundException)
		{
			return false;
		}
	}

	/// <summary>
	/// Frames the guest ended, those held back while a pipeline of theirs is compiled, and pictures that could not
	/// be read back. They only count up, and wrap. Only after <see cref="WantGuestPicture"/> said true.
	/// </summary>
	public static (uint Frames, uint Incomplete, uint Failed) GuestPictureCounts()
	{
		try
		{
			RefiiHostGuestPictureCounts(out uint frames, out uint incomplete, out uint failed);
			return (frames, incomplete, failed);
		}
		catch (EntryPointNotFoundException)
		{
			return default;
		}
	}

	/// <summary>
	/// The pipelines of earlier sessions the driver creates in the background at the start of this one, and those
	/// of them still to come. Zero without a driver, or with a bridge from before the export.
	/// </summary>
	public static (uint Stored, uint Pending) GuestPipelineProgress()
	{
		if (TryGetAbiVersion() is null)
		{
			return default;
		}
		try
		{
			RefiiHostGuestPipelineProgress(out uint stored, out uint pending);
			return (stored, pending);
		}
		catch (EntryPointNotFoundException)
		{
			return default;
		}
	}

	/// <summary>
	/// Starts or stops having the driver deliver its finished pictures. False when the bridge is not up or
	/// predates the export.
	/// </summary>
	public static bool WantGuestPicture(bool wanted)
	{
		if (TryGetAbiVersion() is null)
		{
			return false;
		}
		try
		{
			RefiiHostWantGuestPicture(wanted ? 1 : 0);
			return true;
		}
		catch (EntryPointNotFoundException)
		{
			return false;
		}
	}

	/// <summary>
	/// Copies a picture not had yet into <paramref name="pixels"/> (R8 G8 B8 X8, rows packed), which is made anew
	/// when the picture's size changes. False when there is none. Only after <see cref="WantGuestPicture"/> said true.
	/// </summary>
	public static unsafe bool TakeGuestPicture(ref byte[] pixels, out int width, out int height)
	{
		// Twice at most: once to learn a new size, once with room for it. Should the size change again
		// between the two, the next frame asks again.
		for (int attempt = 0; attempt < 2; ++attempt)
		{
			uint size, w, h;
			fixed (byte* to = pixels)
			{
				size = RefiiHostTakeGuestPicture(to, (uint)pixels.Length, out w, out h);
			}
			if (size == 0)
			{
				break;
			}
			if (size > pixels.Length)
			{
				pixels = new byte[size];
				continue;
			}
			if (size < pixels.Length)
			{
				// Godot's image takes exactly the picture's bytes.
				Array.Resize(ref pixels, (int)size);
			}
			width = (int)w;
			height = (int)h;
			return true;
		}
		width = height = 0;
		return false;
	}
}
