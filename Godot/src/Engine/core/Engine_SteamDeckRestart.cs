using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Godot;

namespace Refii.Core;

/// <summary>
/// Starts the program again in its own place with <see cref="Engine_SteamDeckPad.AllowVariable"/> set.
/// </summary>
/// <remarks>
/// WHY A RESTART. SDL decides about a controller once, when it finds it: before any of this program's
/// code runs, and never again while the controller stays. Setting the variable afterwards changes
/// nothing for a controller that is there, and a Steam Deck's always is.
///
/// <c>execv</c> keeps the process: same id, same parent, same arguments, same standard streams. Whoever
/// started it sees nothing. It cannot repeat itself: the new start finds the variable set, which is
/// checked before anything else, and it does not happen at all when the variable did not take.
/// </remarks>
public static class Engine_SteamDeckRestart
{
	private const uint CloseOnExec = 4;

	/// <summary>
	/// Restarts when a Steam Deck's controls are there and hidden. Returns when there is no need, or
	/// when the system refused, with the program as it was.
	/// </summary>
	public static void IfNeeded()
	{
		if (!Engine_SteamDeckPad.Wanted || DisplayServer.GetName() == "headless" || !HasVirtualPad())
		{
			return;
		}

		string refused = Restart();
		GD.PushWarning("[steam-deck] not started again: " + refused);
	}

	/// <summary>The arguments of a kernel command line (<c>/proc/self/cmdline</c>), as they were given.</summary>
	public static List<byte[]> SplitCommandLine(byte[] line)
	{
		var arguments = new List<byte[]>();
		int start = 0;
		for (int i = 0; i < line.Length; i++)
		{
			if (line[i] == 0)
			{
				arguments.Add(line[start..i]);
				start = i + 1;
			}
		}

		return arguments;
	}

	private static bool HasVirtualPad()
	{
		try
		{
			return Engine_SteamDeckPad.ListsVirtualPad(File.ReadAllText("/proc/bus/input/devices"));
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	/// <summary>Does not return when it succeeds; otherwise says why not.</summary>
	private static string Restart()
	{
		string? program;
		List<byte[]> arguments;
		try
		{
			program = File.ResolveLinkTarget("/proc/self/exe", returnFinalTarget: false)?.FullName;

			// Not Godot's list: that one leaves out what Godot itself understood.
			arguments = SplitCommandLine(File.ReadAllBytes("/proc/self/cmdline"));
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return error.Message;
		}

		if (program is null || !File.Exists(program) || arguments.Count == 0)
		{
			return "its own program file is not known";
		}

		// The C library's environment, which the new start gets; .NET's is a copy.
		if (setenv(Engine_SteamDeckPad.AllowVariable, "1", 1) != 0 ||
			setenv(Engine_SteamDeckPad.SetHereVariable, "1", 1) != 0 ||
			Marshal.PtrToStringUTF8(getenv(Engine_SteamDeckPad.AllowVariable)) != "1")
		{
			return "the variable could not be set";
		}

		GD.Print("[steam-deck] Steam holds the controls and did not start this program: starting again with them");

		IntPtr[] list = new IntPtr[arguments.Count + 1];
		for (int i = 0; i < arguments.Count; i++)
		{
			list[i] = Marshal.AllocHGlobal(arguments[i].Length + 1);
			Marshal.Copy(arguments[i], 0, list[i], arguments[i].Length);
			Marshal.WriteByte(list[i], arguments[i].Length, 0);
		}

		// Nothing that is open here may stay open in the new start: windows, devices, log files.
		_ = close_range(3, uint.MaxValue, CloseOnExec);
		_ = execv(Encoding.UTF8.GetBytes(program + "\0"), list);
		return "error " + Marshal.GetLastPInvokeError();
	}

	[DllImport("libc")]
	private static extern int setenv(
		[MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, int overwrite);

	[DllImport("libc")]
	private static extern IntPtr getenv([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

	[DllImport("libc")]
	private static extern int close_range(uint first, uint last, uint flags);

	[DllImport("libc", SetLastError = true)]
	private static extern int execv(byte[] path, IntPtr[] arguments);
}
