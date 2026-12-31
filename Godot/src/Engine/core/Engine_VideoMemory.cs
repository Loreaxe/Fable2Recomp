using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Godot;

namespace Refii.Core;

/// <summary>
/// How much memory the graphics card has, for the defaults that depend on it. Godot has no call for
/// it, so this asks Vulkan, which also answers where the game draws with Direct3D 12.
/// </summary>
/// <remarks>
/// THE SIZE OF THE CARD, not what is free: free memory changes with every other program, and a
/// default must not. (What is free is asked only before much is loaded at once: <see cref="RoomBytes(long)"/>.) Anything not known for certain (no Vulkan, several cards and none by Godot's
/// name, a phone, macOS, a test) is 0, and at 0 nothing changes and nothing is said.
/// </remarks>
public static partial class Engine_VideoMemory
{
	/// <summary>Stands in for the card's size in MiB, to try a small card's defaults on a large one.</summary>
	public const string OverrideVariable = "REFII_CARD_MEMORY_MB";

	/// <summary>Vulkan's <c>VkPhysicalDeviceType</c>.</summary>
	public enum DeviceKind
	{
		Other = 0,
		Integrated = 1,
		Discrete = 2,
		Virtual = 3,
		Cpu = 4,
	}

	/// <summary>One graphics device as Vulkan describes it.</summary>
	/// <param name="Name">The name, as Godot gives it too.</param>
	/// <param name="Kind">Whether it has memory of its own.</param>
	/// <param name="LocalBytes">Its largest own heap.</param>
	/// <param name="Vendor">The maker's PCI number.</param>
	/// <param name="Chip">The chip's PCI number.</param>
	public readonly record struct Device(string Name, DeviceKind Kind, long LocalBytes, uint Vendor = 0, uint Chip = 0);

	private static readonly Lazy<int> Card = new(Read);

	/// <summary>The memory this process's card can use, in MiB; 0 when it is not known.</summary>
	public static int Megabytes => Card.Value;

	/// <summary>
	/// The device Godot draws with: the one of its name, or the only one there is. Null when that is
	/// open. Pure.
	/// </summary>
	public static Device? Pick(IReadOnlyList<Device> devices, string adapterName)
	{
		Device? only = null;
		int real = 0;
		foreach (Device device in devices)
		{
			if (device.Kind == DeviceKind.Cpu)
			{
				continue;
			}

			if (device.Name.Trim().Equals(adapterName.Trim(), StringComparison.OrdinalIgnoreCase))
			{
				return device;
			}

			only = device;
			++real;
		}

		return real == 1 ? only : null;
	}

	/// <summary>
	/// What a device can use, in MiB. For a chip that shares the system's memory, the larger of the piece
	/// reserved for it and half of all the memory there is. The system does not count the reserved piece as its
	/// own, so it is added again: a handheld with 16 GB is the same one with 1 GB reserved and with 4 GB. Pure.
	/// </summary>
	/// <param name="device">The device.</param>
	/// <param name="systemBytes">The memory the system sees; 0 is not known.</param>
	/// <param name="reservedBytes">The reserved piece where the system tells it (<see cref="ReservedBytes"/>), else 0.</param>
	public static int UsableMegabytes(Device device, long systemBytes, long reservedBytes = 0) => device.Kind switch
	{
		DeviceKind.Discrete or DeviceKind.Virtual => ToMegabytes(device.LocalBytes),
		DeviceKind.Integrated when systemBytes > 0 => ToMegabytes(Shared(device.LocalBytes, systemBytes, reservedBytes)),
		_ => 0,
	};

	private static long Shared(long heap, long system, long reserved)
	{
		if (reserved <= 0)
		{
			// The heap is the reserved piece where it is clearly less than half, or larger than all the system
			// has. In between it is mostly the system's memory by another name (drivers of AMD and Intel do that,
			// some with exactly half), and says nothing.
			reserved = heap < system / 5 * 2 || heap > system ? heap : 0;
		}
		return Math.Max(reserved, (system + reserved) / 2);
	}

	/// <summary>The piece of memory reserved for an AMD chip, from Linux's own files; 0 elsewhere.</summary>
	private static long ReservedBytes(Device device)
	{
		if (device.Kind != DeviceKind.Integrated || !OperatingSystem.IsLinux() || device.Chip == 0)
		{
			return 0;
		}
		foreach (string card in Directory.EnumerateDirectories("/sys/class/drm", "card*"))
		{
			string folder = Path.Combine(card, "device");
			string size = Path.Combine(folder, "mem_info_vram_total");
			if (File.Exists(size) && PciNumber(folder, "vendor") == device.Vendor && PciNumber(folder, "device") == device.Chip &&
				long.TryParse(File.ReadAllText(size).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long bytes))
			{
				return bytes;
			}
		}
		return 0;
	}

	private static uint PciNumber(string folder, string name)
	{
		string text = File.ReadAllText(Path.Combine(folder, name)).Trim();
		return text.StartsWith("0x", StringComparison.Ordinal) &&
			uint.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint number)
			? number
			: 0;
	}

	private static int ToMegabytes(long bytes) => (int)Math.Clamp(bytes >> 20, 0L, int.MaxValue);

	private static int Read()
	{
		if (int.TryParse(System.Environment.GetEnvironmentVariable(OverrideVariable), out int asked) && asked > 0)
		{
			return asked;
		}

		if (Engine_AppRoot.IsAnyTestRunner || Engine_Platform.IsMobileOs ||
			!(OperatingSystem.IsWindows() || OperatingSystem.IsLinux()))
		{
			return 0;
		}

		try
		{
			// No name: nothing is drawn (headless), and no card is looked at.
			string adapter = RenderingServer.GetVideoAdapterName() ?? string.Empty;
			return adapter.Length != 0 && Pick(Devices(), adapter) is { } device
				? UsableMegabytes(device, Engine_MemoryTier.ReadTotalMemoryBytes(), ReservedBytes(device))
				: 0;
		}
		catch (Exception error)
		{
			GD.Print($"[video-memory] not read: {error.Message}");
			return 0;
		}
	}

	private const int MaxDevices = 16;
	private const int DeviceNameBytes = 256;
	private const int MemoryHeaps = 16;
	private const uint DeviceLocalHeap = 1;

	/// <summary>Vulkan's <c>VkInstanceCreateInfo</c>; everything but the type stays empty.</summary>
	[StructLayout(LayoutKind.Sequential)]
	private struct InstanceCreateInfo
	{
		public uint Type;
		public nint Next;
		public uint Flags;
		public nint ApplicationInfo;
		public uint LayerCount;
		public nint Layers;
		public uint ExtensionCount;
		public nint Extensions;
	}

	/// <summary>
	/// The devices of a Vulkan instance made for the question and destroyed again. No logical device
	/// is made, so nothing runs on a card. Empty without Vulkan.
	/// </summary>
	internal static unsafe List<Device> Devices()
	{
		var found = new List<Device>();
		if (!NativeLibrary.TryLoad(OperatingSystem.IsWindows() ? "vulkan-1.dll" : "libvulkan.so.1", out nint library))
		{
			return found;
		}

		// The library stays loaded: Godot uses the same one, and drivers do not like being unloaded.
		var create = (delegate* unmanaged<InstanceCreateInfo*, nint, nint*, int>)NativeLibrary.GetExport(library, "vkCreateInstance");
		var destroy = (delegate* unmanaged<nint, nint, void>)NativeLibrary.GetExport(library, "vkDestroyInstance");
		var enumerate = (delegate* unmanaged<nint, uint*, nint*, int>)NativeLibrary.GetExport(library, "vkEnumeratePhysicalDevices");
		var describe = (delegate* unmanaged<nint, byte*, void>)NativeLibrary.GetExport(library, "vkGetPhysicalDeviceProperties");
		var memory = (delegate* unmanaged<nint, byte*, void>)NativeLibrary.GetExport(library, "vkGetPhysicalDeviceMemoryProperties");

		var info = new InstanceCreateInfo { Type = 1 };
		nint instance = 0;
		if (create(&info, 0, &instance) != 0 || instance == 0)
		{
			return found;
		}

		try
		{
			nint* handles = stackalloc nint[MaxDevices];
			uint count = MaxDevices;
			// Below zero is an error; 5 (incomplete) means there are more than asked for.
			if (enumerate(instance, &count, handles) < 0)
			{
				return found;
			}

			// VkPhysicalDeviceProperties is 824 bytes and VkPhysicalDeviceMemoryProperties 520.
			byte* properties = stackalloc byte[1024];
			byte* heaps = stackalloc byte[1024];
			for (uint i = 0; i < count; ++i)
			{
				describe(handles[i], properties);
				memory(handles[i], heaps);
				found.Add(Parse(new ReadOnlySpan<byte>(properties, 1024), new ReadOnlySpan<byte>(heaps, 1024)));
			}
		}
		finally
		{
			destroy(instance, 0);
		}

		return found;
	}

	/// <summary>
	/// Reads the two structures Vulkan fills. The maker is at 8, the chip at 12, the type at 16 and the name at 20; the heap count is
	/// behind the count and 32 pairs of memory types, and the heaps (size, flags, padding) follow it. Pure.
	/// </summary>
	internal static Device Parse(ReadOnlySpan<byte> properties, ReadOnlySpan<byte> memory)
	{
		const int HeapCountAt = 4 + (32 * 8), HeapsAt = HeapCountAt + 4, HeapStride = 16;
		ReadOnlySpan<byte> name = properties.Slice(20, DeviceNameBytes);
		int end = name.IndexOf((byte)0);
		long largest = 0;
		int count = Math.Min(MemoryMarshal.Read<int>(memory[HeapCountAt..]), MemoryHeaps);
		for (int i = 0; i < count; ++i)
		{
			ReadOnlySpan<byte> heap = memory[(HeapsAt + (i * HeapStride))..];
			if ((MemoryMarshal.Read<uint>(heap[8..]) & DeviceLocalHeap) != 0)
			{
				largest = Math.Max(largest, MemoryMarshal.Read<long>(heap));
			}
		}

		return new Device(Encoding.UTF8.GetString(end < 0 ? name : name[..end]),
			(DeviceKind)MemoryMarshal.Read<int>(properties[16..]), largest,
			MemoryMarshal.Read<uint>(properties[8..]), MemoryMarshal.Read<uint>(properties[12..]));
	}
}
