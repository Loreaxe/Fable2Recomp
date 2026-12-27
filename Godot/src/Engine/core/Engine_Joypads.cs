using Godot;

namespace Refii.Core;

/// <summary>
/// THE JOYPAD ROSTER, as the game reads it: which joypads are connected, whether each has a gamepad
/// mapping, what it says it is, and its motors. Godot's joypads, plus the debug channel's dummy
/// (<see cref="Engine_DummyJoypad"/>) while that is connected.
/// </summary>
/// <remarks>
/// Buttons and axes are not here: every joypad's, the dummy's included, are Godot's polled state
/// (<c>Input.IsJoyButtonPressed</c>, <c>Input.GetJoyAxis</c>), which <c>Input.ParseInputEvent</c>
/// writes for any device id. What Godot keeps per CONNECTED device only — the enumeration, the
/// mapping, the identity, the vibration — is what this answers, and with no dummy connected every
/// answer is Godot's own.
/// </remarks>
public static class Engine_Joypads
{
	/// <summary>The connected joypads' ids.</summary>
	public static int[] Connected()
	{
		Godot.Collections.Array<int> godot = Input.GetConnectedJoypads();
		try
		{
			var real = new int[godot.Count];
			for (int i = 0; i < real.Length; ++i)
			{
				real[i] = godot[i];
			}

			if (Engine_SteamDeckPad.SetHere)
			{
				real = Engine_SteamDeckPad.WithoutTwins(real, GuidIds);
			}

			return Engine_DummyJoypad.Connected ? Engine_DummyJoypad.Roster(real) : real;
		}
		finally
		{
			((Godot.Collections.Array)godot).Dispose();
		}
	}

	/// <summary>
	/// The ids in the joypad's own GUID: the driver names a virtual controller after the one behind it.
	/// None for a device that is no gamepad (a keyboard's receiver): the Deck's controls do not double it.
	/// </summary>
	private static (int Vendor, int Product) GuidIds(int joypad) =>
		Known(joypad) ? Engine_ControllerFamily.GuidIds(Input.GetJoyGuid(joypad)) ?? (0, 0) : (0, 0);

	/// <summary>Whether <paramref name="joypad"/> has a gamepad mapping.</summary>
	/// <remarks>
	/// Godot's <c>Input.IsJoyKnown</c> is false for a joypad that got the platform's fallback mapping,
	/// and Android gives that mapping to every joypad its list does not name (a Bluetooth pad whose
	/// name is not in the list): such a pad arrives with the standard buttons and axes and plays like
	/// any other, so it is a gamepad here (<see cref="Mapped"/>).
	/// </remarks>
	public static bool Known(int joypad) =>
		Mapped(Engine_DummyJoypad.Is(joypad), Input.IsJoyKnown(joypad), FallbackMapping);

	/// <summary>Whether <paramref name="joypad"/> plays on Godot's fallback mapping, not one of its own.</summary>
	public static bool FallbackMapped(int joypad) =>
		!Engine_DummyJoypad.Is(joypad) && !Input.IsJoyKnown(joypad) && FallbackMapping;

	/// <summary>Whether the platform gives a joypad its list does not name a fallback mapping: Godot sets one on the phone only.</summary>
	private static bool FallbackMapping => Engine_Platform.IsAndroid;

	/// <summary>
	/// Whether a connected joypad arrives as a gamepad: the debug channel's dummy, one Godot has a
	/// mapping for, or any joypad where the platform maps the rest too.
	/// </summary>
	/// <param name="dummy">The debug channel's dummy joypad.</param>
	/// <param name="godotKnown">Godot's <c>Input.IsJoyKnown</c>: false for a fallback-mapped joypad.</param>
	/// <param name="fallbackMapping">Whether the platform gives every other joypad a fallback mapping (Android).</param>
	public static bool Mapped(bool dummy, bool godotKnown, bool fallbackMapping) =>
		dummy || godotKnown || fallbackMapping;

	/// <summary>The joypad's device name.</summary>
	public static string Name(int joypad) =>
		Engine_DummyJoypad.Is(joypad) ? Engine_DummyJoypad.Name : Input.GetJoyName(joypad);

	/// <summary>The joypad's SDL GUID.</summary>
	public static string Guid(int joypad) =>
		Engine_DummyJoypad.Is(joypad) ? Engine_DummyJoypad.Guid : Input.GetJoyGuid(joypad);

	/// <summary>The joypad's USB vendor and product ids, 0 where the platform states none.</summary>
	public static (int Vendor, int Product) Ids(int joypad)
	{
		if (Engine_DummyJoypad.Is(joypad))
		{
			return Engine_DummyJoypad.Ids;
		}

		int vendor = 0, product = 0;
		Godot.Collections.Dictionary info = Input.GetJoyInfo(joypad);
		try
		{
			if (info.TryGetValue("vendor_id", out Variant v) && v.VariantType == Variant.Type.Int)
			{
				vendor = v.AsInt32();
			}

			if (info.TryGetValue("product_id", out Variant p) && p.VariantType == Variant.Type.Int)
			{
				product = p.AsInt32();
			}
		}
		finally
		{
			info.Dispose();
		}

		return (vendor, product);
	}

	/// <summary>Starts the joypad's motors (0..1 each), until stopped.</summary>
	public static void StartVibration(int joypad, float weak, float strong)
	{
		if (Engine_DummyJoypad.Is(joypad))
		{
			Engine_DummyJoypad.StartVibration(weak, strong);
			return;
		}

		Input.StartJoyVibration(joypad, weak, strong, 0f);
	}

	/// <summary>Stops the joypad's motors.</summary>
	public static void StopVibration(int joypad)
	{
		if (Engine_DummyJoypad.Is(joypad))
		{
			Engine_DummyJoypad.StopVibration();
			return;
		}

		Input.StopJoyVibration(joypad);
	}
}
