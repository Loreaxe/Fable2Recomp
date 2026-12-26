namespace Refii.Tests.Titles;

using System;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>
/// Fable 3's ten-save limit (Fable3/src/hooks/src/save_limit_hooks.cpp): the game compares its save count
/// against a compiled 5 at five places in each build, and each place has its own row sending the answer
/// against ten to that compare's two ways on. A row missing from one build, or sent to the wrong way on,
/// leaves that one place at five: the game then makes a sixth save but dims New Game, or refuses a save
/// the Options screen offered. Each address here was read in that build's executable: the row sits on the
/// compare, "true" is where the game goes at its limit and "false" where it goes under it.
/// </summary>
[TestSuite]
public sealed class Fable3SaveLimitRowsTests
{
	private const string Hook = "RefiiF3SaveLimitReached";

	private const string Tu3Config = "Fable3/versions/Fable3TU3/refiii_config.toml";

	private const string DiscConfig = "Fable3/versions/Fable3/refiii_config.toml";

	private static string Row(string address, string register, string atLimit, string underLimit) =>
		"\n[[midasm_hook]]\n" +
		"name = \"" + Hook + "\"\n" +
		"address = " + address + "\n" +
		"registers = [\"" + register + "\"]\n" +
		"jump_address_on_true = " + atLimit + "\n" +
		"jump_address_on_false = " + underLimit + "\n";

	private static int CountOf(string text, string part)
	{
		int count = 0;
		for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0;
			 at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
		{
			count++;
		}

		return count;
	}

	private static void AssertRows(string config, params string[] rows)
	{
		string text = RepoSourceHelper.ReadRepoFile(config);
		AssertThat(CountOf(text, "name = \"" + Hook + "\"\n"))
			.OverrideFailureMessage($"{config}: rows named {Hook}").IsEqual(rows.Length);
		foreach (string row in rows)
		{
			AssertThat(CountOf(text, row)).OverrideFailureMessage($"{config}: missing or changed row{row}").IsEqual(1);
		}
	}

	[TestCase]
	public void TheTitleUpdateAnswersAllFiveComparesAgainstTen()
	{
		AssertRows(Tu3Config,
			Row("0x822F85FC", "r3", "0x822F8738", "0x822F8604"),   // the save create
			Row("0x82318FDC", "r3", "0x82318FE4", "0x823190B4"),   // the front end's continue
			Row("0x82319EA8", "r3", "0x82319EB0", "0x82319D8C"),   // the splash's accept
			Row("0x825F63C4", "r11", "0x825F63CC", "0x825F63E0"),  // Options, New Game chosen
			Row("0x825F4700", "r11", "0x825F4708", "0x825F471C")); // Options shown, New Game dimmed
	}

	[TestCase]
	public void TheDiscAnswersAllFiveComparesAgainstTen()
	{
		AssertRows(DiscConfig,
			Row("0x822F4D54", "r3", "0x822F4E90", "0x822F4D5C"),   // the save create
			Row("0x823128D8", "r3", "0x823128E0", "0x823128F4"),   // the front end's continue
			Row("0x823133F8", "r3", "0x82313400", "0x823132DC"),   // the splash's accept
			Row("0x825CB89C", "r11", "0x825CB8A4", "0x825CB8B8"),  // Options, New Game chosen
			Row("0x825C9C60", "r11", "0x825C9C68", "0x825C9C78")); // Options shown, New Game dimmed
	}

	[TestCase]
	public void TheHookAnswersAtTenAndGodotStatesTheSameNumber()
	{
		string source = RepoSourceHelper.ReadRepoFile("Fable3/src/hooks/src/save_limit_hooks.cpp");
		AssertThat(source.Contains("constexpr uint32_t kSaveSlots = 10u;", StringComparison.Ordinal)).IsTrue();
		AssertThat(source.Contains("bool " + Hook + "(PPCRegister& count) {", StringComparison.Ordinal)).IsTrue();
		AssertThat(source.Contains("return count.u32 >= kSaveSlots;", StringComparison.Ordinal)).IsTrue();
		AssertThat(Refii.Core.Engine_Title.Fable3.SaveSlots).IsEqual(10);
	}
}
