namespace Refii.Titles.Fable3;

/// <summary>
/// The functions the Fable III PC build puts on keys that the 360 scheme binds to nothing, as the
/// guest tick actions that run them on the 360 guest's own functions
/// (Fable3/src/hooks/src/pc_extras.cpp): the quicksave (the manual-save test, then the save), the
/// safety toggle and the world map from the world. The first two name the local player they are
/// for, so either player's input can carry them. Pure, so the tests can run it.
/// </summary>
/// <remarks>
/// The PC's lite pause (P) has no action: the 360 builds do not hold the function
/// behind it (pc_extras.cpp's header).
/// </remarks>
public static class Fable3PcExtras
{
	/// <summary>`pc-extra:quicksave:&lt;p&gt;`.</summary>
	public static string QuickSave(int player) => "pc-extra:quicksave:" + Fable3ActingPlayer.Field(player);

	/// <summary>`pc-extra:safety:&lt;p&gt;`.</summary>
	public static string Safety(int player) => "pc-extra:safety:" + Fable3ActingPlayer.Field(player);

	/// <summary>
	/// `pc-extra:worldmap:1` — the PC's M: the world map opened from the world, by the guest's own
	/// `GUI.ToggleWorldMap(true, true)`. Player one's only (the native opens it for the local hero);
	/// the guest side refuses it while a map is entered, in the Sanctuary, in an online game, and
	/// wherever the game itself would not let START into the Sanctuary (pc_extras_rule.h).
	/// </summary>
	public const string WorldMap = "pc-extra:worldmap:1";
}
