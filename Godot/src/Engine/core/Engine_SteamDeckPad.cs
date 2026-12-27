using System;
using System.Collections.Generic;
using System.IO;

namespace Refii.Core;

/// <summary>
/// A Steam Deck's own controls, in a program Steam did not start.
/// </summary>
/// <remarks>
/// While Steam runs, it takes the Deck's controls and hands them on as a virtual controller
/// (28de:11ff). SDL, which reads the controllers for Godot, leaves that one out unless
/// <see cref="AllowVariable"/> is set, and Steam sets it only for what it starts itself. Started from
/// the desktop, the game then has no controller at all.
///
/// SDL has a reason: the virtual controller doubles a real one. So the variable is set on a Steam Deck
/// only, only when nobody has set it, and <see cref="WithoutTwins"/> then keeps the doubles away.
/// </remarks>
public static class Engine_SteamDeckPad
{
	/// <summary>SDL's switch for Steam's virtual controller.</summary>
	public const string AllowVariable = "SDL_GAMECONTROLLER_ALLOW_STEAM_VIRTUAL_GAMEPAD";

	/// <summary>Set beside <see cref="AllowVariable"/> where this program set it and not Steam. Inherited by the game.</summary>
	public const string SetHereVariable = "REFII_STEAM_DECK_PAD";

	private const int Valve = 0x28de;
	private const int SteamVirtual = 0x11ff;
	private const int DeckBuiltIn = 0x1205;

	private static readonly Lazy<bool> Deck = new(() => OperatingSystem.IsLinux() &&
		IsDeckBoard(ReadDmi("board_vendor"), ReadDmi("board_name")));

	/// <summary>Whether this program let Steam's virtual controller in, and so has to look for doubles.</summary>
	public static bool SetHere { get; } = System.Environment.GetEnvironmentVariable(SetHereVariable) == "1";

	/// <summary>
	/// Whether the variable has to be set: on a Steam Deck where nobody set it, to whatever value.
	/// </summary>
	public static bool Wanted => Wants(Deck.Value, System.Environment.GetEnvironmentVariable(AllowVariable));

	/// <summary>As <see cref="Wanted"/>, for the given machine and value; null is not set.</summary>
	public static bool Wants(bool isDeck, string? value) => isDeck && value is null;

	/// <summary>Whether these DMI names are a Steam Deck's: Valve's "Jupiter" (LCD) or "Galileo" (OLED) board.</summary>
	public static bool IsDeckBoard(string vendor, string board) =>
		vendor == "Valve" && (board is "Jupiter" or "Galileo");

	/// <summary>
	/// Whether the kernel's list of input devices (<c>/proc/bus/input/devices</c>) has Steam's virtual
	/// controller: without Steam there is none, and SDL reads the Deck's controls directly.
	/// </summary>
	public static bool ListsVirtualPad(string devices)
	{
		foreach (string line in devices.Split('\n'))
		{
			if (line.StartsWith("I:", StringComparison.Ordinal) &&
				line.Contains("Vendor=28de Product=11ff", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// The controllers to use of <paramref name="connected"/>: a virtual one only while no other
	/// controller is attached, which it may double, and the Deck's own only while there is no virtual
	/// one, which doubles it.
	/// </summary>
	public static int[] WithoutTwins(IReadOnlyList<int> connected, Func<int, (int Vendor, int Product)> ids)
	{
		var kinds = new (int Vendor, int Product)[connected.Count];
		bool external = false;
		bool isVirtual = false;
		for (int i = 0; i < kinds.Length; i++)
		{
			kinds[i] = ids(connected[i]);
			external |= kinds[i].Vendor != 0 && kinds[i] != (Valve, SteamVirtual) && kinds[i] != (Valve, DeckBuiltIn);
			isVirtual |= kinds[i] == (Valve, SteamVirtual);
		}

		var used = new List<int>(kinds.Length);
		for (int i = 0; i < kinds.Length; i++)
		{
			bool twin = (kinds[i] == (Valve, SteamVirtual) && external) || (kinds[i] == (Valve, DeckBuiltIn) && isVirtual);
			if (!twin)
			{
				used.Add(connected[i]);
			}
		}

		return used.ToArray();
	}

	/// <summary>Adds the variable to a program this one is about to start, where it is wanted.</summary>
	public static void AddTo(IDictionary<string, string> environment)
	{
		if (Wanted)
		{
			environment[AllowVariable] = "1";
			environment[SetHereVariable] = "1";
		}
	}

	private static string ReadDmi(string name)
	{
		try
		{
			return File.ReadAllText("/sys/devices/virtual/dmi/id/" + name).Trim();
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return string.Empty;
		}
	}
}
