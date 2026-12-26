namespace Refii.Titles.Fable3;

/// <summary>
/// What the last read of the guest's map table said (RefiiHostGetFable3MapTable, word 0: the holder
/// the guest presents now, 0 for none): whose pieces <see cref="Fable3MapTable"/> holds, and whether
/// the table is up. Two facts, kept apart — the holder outlives the close (the pieces of a map
/// opened again are the same ones), the table does not. Pure, so the tests run it.
/// </summary>
public struct Fable3MapPresence
{
	/// <summary>The holder whose pieces are held: the last one presented, 0 before the first.</summary>
	public uint Holder { get; private set; }

	/// <summary>Whether the guest presented a table at the last read. The frames between two guest
	/// frames repeat this, so a closed map stays closed.</summary>
	public bool Up { get; private set; }

	/// <summary>
	/// Takes one read. True when <paramref name="holder"/> is another table than the one held, whose
	/// pieces go; a read of no holder takes the table down and keeps the pieces.
	/// </summary>
	public bool Read(uint holder)
	{
		Up = holder != 0u;
		if (holder == 0u || holder == Holder)
		{
			return false;
		}

		Holder = holder;
		return true;
	}
}
