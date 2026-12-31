using System;
using System.Runtime.InteropServices;
using Godot;

namespace Refii.Core;

/// <summary>What is free on the graphics card now, by Vulkan's <c>VK_EXT_memory_budget</c>.</summary>
public static partial class Engine_VideoMemory
{
	private static readonly object BudgetGate = new();
	private static BudgetReader? _budget;
	private static bool _budgetTried;
	private static bool _budgetReported;

	/// <summary>
	/// How much may be loaded onto the card at once, in bytes, given what Godot holds; 0 when it is full, null
	/// when neither its size nor what is free is known. The first call makes a Vulkan instance of its own and
	/// keeps it, so not for the main thread.
	/// </summary>
	internal static long? RoomBytes(long godotBytes) => RoomBytes(ReadBudget, Simulated(), Megabytes, godotBytes);

	/// <summary>The same for a driver, a simulated card and a card's size. A driver that fails counts as one that does not tell.</summary>
	internal static long? RoomBytes(Func<(int Budget, int Used)?> driver, int simulated, int cardMegabytes, long godotBytes)
	{
		(int Budget, int Used)? now = null;
		string failed = string.Empty;
		try
		{
			now = driver();
		}
		catch (Exception error)
		{
			failed = $" ({error.Message})";
		}
		int? free = FreeMegabytes(now, simulated);
		int? room = Engine_CardMemoryFigures.Room(free, cardMegabytes, ToMegabytes(godotBytes));
		if (!_budgetReported)
		{
			_budgetReported = true;
			GD.Print(free is { } known && now is { } read
				? $"[video-memory] free on the card: {known} MiB (this process holds {read.Used} of {read.Budget}); room for {room} MiB"
				: $"[video-memory] what is free on the card is not known{failed}; " + (room is { } left
					? $"room for {left} MiB by its size"
					: $"nor is its size; at most {Engine_CardMemoryFigures.RoomWhenUnknown} MiB of the scene's textures are whole"));
		}
		return (long?)room << 20;
	}

	/// <summary>
	/// What this process may still take, in MiB, or null where the driver does not tell. A smaller card that is
	/// tried out (<see cref="OverrideVariable"/>) is as full as the real one would be with it. Pure.
	/// </summary>
	/// <param name="now">What the driver would let the process hold, and what it holds.</param>
	/// <param name="simulated">The size of the card tried out, or 0.</param>
	internal static int? FreeMegabytes((int Budget, int Used)? now, int simulated) => now is not { } read ? null
		: Math.Max(0, (simulated > 0
			? Math.Min(read.Budget, simulated - Engine_CardMemoryFigures.DesktopMegabytes)
			: read.Budget) - read.Used);

	private static int Simulated() =>
		int.TryParse(System.Environment.GetEnvironmentVariable(OverrideVariable), out int asked) && asked > 0 ? asked : 0;

	private static (int Budget, int Used)? ReadBudget()
	{
		if (Engine_AppRoot.IsAnyTestRunner || !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux()))
		{
			return null;
		}
		lock (BudgetGate)
		{
			if (!_budgetTried)
			{
				_budgetTried = true;
				_budget = BudgetReader.Open(RenderingServer.GetVideoAdapterName() ?? string.Empty);
			}
			return _budget?.Read();
		}
	}

	/// <summary>
	/// Reads the two arrays of <c>VkPhysicalDeviceMemoryBudgetPropertiesEXT</c>: 16 budgets at 16, 16 uses at 144.
	/// The heap is the largest own one; a chip that shares the system's memory may use all heaps. Pure.
	/// </summary>
	internal static (int Budget, int Used)? ParseBudget(ReadOnlySpan<byte> budget, ReadOnlySpan<byte> memory, DeviceKind kind)
	{
		const int HeapCountAt = 4 + (32 * 8), HeapsAt = HeapCountAt + 4, HeapStride = 16, BudgetsAt = 16, UsesAt = 144;
		int count = Math.Min(MemoryMarshal.Read<int>(memory[HeapCountAt..]), MemoryHeaps);
		long largest = -1, allowed = 0, used = 0;
		for (int i = 0; i < count; ++i)
		{
			ReadOnlySpan<byte> heap = memory[(HeapsAt + (i * HeapStride))..];
			long size = MemoryMarshal.Read<long>(heap);
			long heapAllowed = MemoryMarshal.Read<long>(budget[(BudgetsAt + (i * 8))..]);
			long heapUsed = MemoryMarshal.Read<long>(budget[(UsesAt + (i * 8))..]);
			if (kind == DeviceKind.Integrated)
			{
				(allowed, used) = (allowed + heapAllowed, used + heapUsed);
			}
			else if ((MemoryMarshal.Read<uint>(heap[8..]) & DeviceLocalHeap) != 0 && size > largest)
			{
				(largest, allowed, used) = (size, heapAllowed, heapUsed);
			}
		}
		return allowed > 0 ? (ToMegabytes(allowed), ToMegabytes(used)) : null;
	}

	/// <summary>An instance kept for the question, as the answer is wanted every few seconds.</summary>
	private sealed unsafe class BudgetReader
	{
		private const uint Version11 = (1u << 22) | (1u << 12);
		private const uint MemoryProperties2 = 1000059006;
		private const uint MemoryBudget = 1000237000;

		private readonly nint _device;
		private readonly DeviceKind _kind;
		private readonly delegate* unmanaged<nint, byte*, void> _memory2;

		private BudgetReader(nint device, DeviceKind kind, delegate* unmanaged<nint, byte*, void> memory2)
		{
			_device = device;
			_kind = kind;
			_memory2 = memory2;
		}

		/// <summary>The reader for the device Godot draws with, or null where it cannot answer.</summary>
		public static BudgetReader? Open(string adapterName)
		{
			if (adapterName.Length == 0 ||
				!NativeLibrary.TryLoad(OperatingSystem.IsWindows() ? "vulkan-1.dll" : "libvulkan.so.1", out nint library))
			{
				return null;
			}

			var create = (delegate* unmanaged<InstanceCreateInfo*, nint, nint*, int>)NativeLibrary.GetExport(library, "vkCreateInstance");
			var destroy = (delegate* unmanaged<nint, nint, void>)NativeLibrary.GetExport(library, "vkDestroyInstance");
			var find = (delegate* unmanaged<nint, byte*, nint>)NativeLibrary.GetExport(library, "vkGetInstanceProcAddr");

			// VkApplicationInfo: type, next, name, version, engine, version, and the API's version at 44.
			byte* application = stackalloc byte[48];
			new Span<byte>(application, 48).Clear();
			*(uint*)(application + 44) = Version11;
			var info = new InstanceCreateInfo { Type = 1, ApplicationInfo = (nint)application };
			nint made = 0;
			if (create(&info, 0, &made) != 0 || made == 0)
			{
				return null;
			}

			nint instance = made;
			BudgetReader? reader = Find(instance, adapterName, name =>
			{
				fixed (byte* text = System.Text.Encoding.ASCII.GetBytes(name + "\0"))
				{
					return find(instance, text);
				}
			});
			if (reader is null)
			{
				destroy(instance, 0);
			}
			return reader;
		}

		private static BudgetReader? Find(nint instance, string adapterName, Func<string, nint> function)
		{
			var enumerate = (delegate* unmanaged<nint, uint*, nint*, int>)function("vkEnumeratePhysicalDevices");
			var describe = (delegate* unmanaged<nint, byte*, void>)function("vkGetPhysicalDeviceProperties");
			var memory = (delegate* unmanaged<nint, byte*, void>)function("vkGetPhysicalDeviceMemoryProperties");
			var extensions = (delegate* unmanaged<nint, byte*, uint*, byte*, int>)function("vkEnumerateDeviceExtensionProperties");
			var memory2 = (delegate* unmanaged<nint, byte*, void>)function("vkGetPhysicalDeviceMemoryProperties2");
			if (enumerate == null || describe == null || memory == null || extensions == null || memory2 == null)
			{
				return null;
			}

			nint* handles = stackalloc nint[MaxDevices];
			uint count = MaxDevices;
			if (enumerate(instance, &count, handles) < 0)
			{
				return null;
			}

			var devices = new Device[count];
			var properties = new byte[1024];
			var heaps = new byte[1024];
			var versions = new uint[count];
			for (int i = 0; i < count; ++i)
			{
				fixed (byte* p = properties, h = heaps)
				{
					describe(handles[i], p);
					memory(handles[i], h);
				}
				devices[i] = Parse(properties, heaps);
				versions[i] = MemoryMarshal.Read<uint>(properties);
			}

			if (Pick(devices, adapterName) is not { } picked)
			{
				return null;
			}
			int at = Array.IndexOf(devices, picked);
			// Two alike cannot be told apart, and one of them may be empty.
			if (versions[at] < Version11 || Array.LastIndexOf(devices, picked) != at || !HasBudget(handles[at], extensions))
			{
				return null;
			}
			return new BudgetReader(handles[at], picked.Kind, memory2);
		}

		private static bool HasBudget(nint device, delegate* unmanaged<nint, byte*, uint*, byte*, int> extensions)
		{
			const int Stride = 260; // the name's 256 bytes and a version
			uint count = 0;
			if (extensions(device, null, &count, null) < 0 || count == 0)
			{
				return false;
			}
			var list = new byte[count * Stride];
			fixed (byte* p = list)
			{
				if (extensions(device, null, &count, p) < 0)
				{
					return false;
				}
			}
			ReadOnlySpan<byte> wanted = "VK_EXT_memory_budget\0"u8;
			for (int i = 0; i < count; ++i)
			{
				if (list.AsSpan(i * Stride, 256).StartsWith(wanted))
				{
					return true;
				}
			}
			return false;
		}

		public (int Budget, int Used)? Read()
		{
			// The budget structure is 272 bytes; the other is a type, a pointer and the 520 bytes of the plain answer.
			byte* budget = stackalloc byte[272];
			byte* memory = stackalloc byte[536];
			new Span<byte>(budget, 272).Clear();
			new Span<byte>(memory, 536).Clear();
			*(uint*)budget = MemoryBudget;
			*(uint*)memory = MemoryProperties2;
			*(nint*)(memory + 8) = (nint)budget;
			_memory2(_device, memory);
			return ParseBudget(new ReadOnlySpan<byte>(budget, 272), new ReadOnlySpan<byte>(memory + 16, 520), _kind);
		}
	}
}
