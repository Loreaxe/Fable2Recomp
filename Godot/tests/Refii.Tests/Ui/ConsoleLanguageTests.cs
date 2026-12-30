namespace Refii.Tests.Ui;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GdUnit4;
using static GdUnit4.Assertions;
using Refii.Host;
using Refii.Launcher.Core;
using Refii.Text;

/// <summary>
/// The console's language and country the host states to the guest
/// (<see cref="Engine_ConsoleLanguage"/>, #197): a Russian system starts a disc that ships Russian
/// in Russian, instead of every install being an English console. Strings and numbers; the one
/// install read is a temporary folder.
/// </summary>
[TestSuite]
public class ConsoleLanguageTests
{
	private static readonly Engine_ConsoleLanguage.Console Russian = new(12, 88);

	[TestCase]
	public void ASystemLocaleNamesItsConsoleLanguageAndCountry()
	{
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "ru_RU")).IsEqual(Russian);
		AssertThat(Engine_ConsoleLanguage.Resolve(null, "ru_RU.UTF-8")).IsEqual(Russian);
		AssertThat(Engine_ConsoleLanguage.Resolve("", "ru")).IsEqual(Russian);
		AssertThat(Engine_ConsoleLanguage.Resolve("System", "pl-PL")).IsEqual(new Engine_ConsoleLanguage.Console(11, 82));
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "ko_KR")).IsEqual(new Engine_ConsoleLanguage.Console(7, 56));
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "de_AT")).IsEqual(new Engine_ConsoleLanguage.Console(3, 5));
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "en_GB")).IsEqual(new Engine_ConsoleLanguage.Console(1, 35));
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "en_US")).IsEqual(Engine_ConsoleLanguage.English);
	}

	[TestCase]
	public void ChineseIsTraditionalOrSimplifiedByScriptThenCountry()
	{
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "zh_TW")).IsEqual(new Engine_ConsoleLanguage.Console(8, 101));
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "zh_HK")).IsEqual(new Engine_ConsoleLanguage.Console(8, 39));
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "zh-Hant")).IsEqual(new Engine_ConsoleLanguage.Console(8, 101));
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "zh_CN")).IsEqual(new Engine_ConsoleLanguage.Console(10, 20));
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "zh")).IsEqual(new Engine_ConsoleLanguage.Console(10, 20));
	}

	/// <summary>Czech, Hungarian and Slovak were never console languages: an English console in their country.</summary>
	[TestCase]
	public void ALanguageTheConsoleNeverHadIsReachedByItsCountry()
	{
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "cs_CZ")).IsEqual(new Engine_ConsoleLanguage.Console(1, 23));
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "hu")).IsEqual(new Engine_ConsoleLanguage.Console(1, 42));
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "sk_SK")).IsEqual(new Engine_ConsoleLanguage.Console(1, 93));
	}

	/// <summary>The locale comes before the language in the guest's list, so a country that reads another language is not stated.</summary>
	[TestCase]
	public void ACountryNeverOverrulesTheSystemsLanguage()
	{
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "en_CZ")).IsEqual(Engine_ConsoleLanguage.English);
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "ru_PL")).IsEqual(Russian);
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "ru_UA")).IsEqual(new Engine_ConsoleLanguage.Console(12, 102));
		AssertThat(Engine_ConsoleLanguage.Resolve("system", "es_MX")).IsEqual(new Engine_ConsoleLanguage.Console(5, 71));
	}

	[TestCase]
	public void AnUnreadableLocaleIsTheEnglishConsole()
	{
		foreach (string? locale in new[] { null, "", " ", "C", "C.UTF-8", "POSIX", "12", "x" })
		{
			AssertThat(Engine_ConsoleLanguage.Resolve("system", locale))
				.OverrideFailureMessage($"locale '{locale}'").IsEqual(Engine_ConsoleLanguage.English);
		}

		AssertThat(Engine_ConsoleLanguage.Resolve("system", "tlh_ZZ")).IsEqual(Engine_ConsoleLanguage.English);
	}

	[TestCase]
	public void AChosenLanguageOutranksTheSystem()
	{
		AssertThat(Engine_ConsoleLanguage.Resolve("ru", "en_US")).IsEqual(Russian);
		AssertThat(Engine_ConsoleLanguage.Resolve("en", "ru_RU")).IsEqual(Engine_ConsoleLanguage.English);
		AssertThat(Engine_ConsoleLanguage.Resolve("zh-TW", "ru_RU")).IsEqual(new Engine_ConsoleLanguage.Console(8, 101));
	}

	/// <summary>
	/// Fable 3's <c>language/cultures.loc</c> names each culture by a console language id (first
	/// column) or locale id (second): the rows of the cultures its USA / Europe disc ships. Each
	/// culture's own tag must state the id its row is found by.
	/// </summary>
	[TestCase]
	public void EveryCultureOfTheFable3DiscIsReachedByItsOwnTag()
	{
		(string Tag, int Language, int Locale)[] rows =
		{
			("ru-RU", 12, 0), ("pl-PL", 11, 0), ("ko-KR", 7, 0), ("zh-TW", 8, 34),
			("cs-CZ", 0, 9), ("hu-HU", 0, 16), ("sk-SK", 0, 29),
		};
		foreach ((string tag, int language, int locale) in rows)
		{
			Engine_ConsoleLanguage.Console console = Engine_ConsoleLanguage.Resolve(tag, "en_US");
			if (language != 0)
			{
				AssertThat(console.Language).OverrideFailureMessage(tag + " language").IsEqual(language);
			}

			if (locale != 0)
			{
				AssertThat(Engine_ConsoleLanguage.Locale(console)).OverrideFailureMessage(tag + " locale").IsEqual(locale);
			}
		}

		// An English console reaches none of them: language 1 is the en-uk row, locale 36 no row.
		AssertThat(Engine_ConsoleLanguage.English.Language).IsEqual(1);
		AssertThat(Engine_ConsoleLanguage.Locale(Engine_ConsoleLanguage.English)).IsEqual(36);
	}

	[TestCase]
	public void TheSettingsChoicesAreAllReadable()
	{
		string[] choices = Engine_ConsoleLanguage.Choices.Split(',');
		AssertThat(choices[0]).StartsWith(Engine_ConsoleLanguage.FromSystem + "|");
		var seen = new HashSet<Engine_ConsoleLanguage.Console>();
		foreach (string choice in choices.Skip(1))
		{
			string value = choice.Split('|')[0];
			Engine_ConsoleLanguage.Console console = Engine_ConsoleLanguage.Resolve(value, null);
			AssertThat(seen.Add(console)).OverrideFailureMessage(value + " repeats another choice").IsTrue();
			AssertThat(value == "en" || console != Engine_ConsoleLanguage.English)
				.OverrideFailureMessage(value + " reads as English").IsTrue();
		}
	}

	[TestCase]
	public void TheSettingIsBothTitlesAndTheRawIdsAreNotOffered()
	{
		foreach (Refii.Core.Engine_Title title in new[] { Refii.Core.Engine_Title.Fable2, Refii.Core.Engine_Title.Fable3 })
		{
			IReadOnlyList<RuntimeCVarDefinition> all = RuntimeCVarSet.For(title);
			RuntimeCVarDefinition setting = all.Single(d => d.Name == Engine_ConsoleLanguage.Key);
			AssertThat(setting.DefaultValue).IsEqual(Engine_ConsoleLanguage.FromSystem);
			AssertThat(setting.AllowedValues).IsEqual(Engine_ConsoleLanguage.Choices);
			AssertThat(setting.NeedsRestart).IsTrue();
			AssertThat(RuntimeConfig.ShouldShowCVar(setting)).IsTrue();

			// The host states these two itself, so a number typed for them would do nothing.
			foreach (string raw in new[] { "user_language", "user_country" })
			{
				AssertThat(RuntimeConfig.ShouldShowCVar(all.Single(d => d.Name == raw)))
					.OverrideFailureMessage(raw + " is still offered").IsFalse();
			}
		}
	}

	[TestCase]
	public void TheGuestIsToldTheConsoleOnItsCommandLine()
	{
		AssertThat(string.Join(" ", Engine_ConsoleLanguage.GuestArguments(Russian)))
			.IsEqual("--user_language=12 --user_country=88");

		try
		{
			Engine_ConsoleLanguage.UseForTests(Russian);
			List<string> stated = HostBridge.StatedArguments(string.Empty, "--first=1");
			AssertThat(stated[0]).IsEqual("--first=1");
			AssertThat(stated.Contains("--user_language=12")).IsTrue();
			AssertThat(stated.Contains("--user_country=88")).IsTrue();

			// Unset, a test host is the English console every install was before.
			Engine_ConsoleLanguage.UseForTests(null);
			stated = HostBridge.StatedArguments(string.Empty);
			AssertThat(stated.Contains("--user_language=1")).IsTrue();
			AssertThat(stated.Contains("--user_country=103")).IsTrue();
		}
		finally
		{
			Engine_ConsoleLanguage.UseForTests(null);
		}
	}

	[TestCase]
	public void Fable2ReadsTheLocalesCultureThenTheLanguages()
	{
		AssertThat(string.Join(",", Engine_ConsoleLanguage.Cultures(Engine_ConsoleLanguage.English))).IsEqual("en-us");
		AssertThat(string.Join(",", Engine_ConsoleLanguage.Cultures(Russian))).IsEqual("ru-ru");
		AssertThat(string.Join(",", Engine_ConsoleLanguage.Cultures(Engine_ConsoleLanguage.Resolve("cs", null))))
			.IsEqual("cs-cz,en-us");
		AssertThat(string.Join(",", Engine_ConsoleLanguage.Cultures(Engine_ConsoleLanguage.Resolve("fr_BE", null))))
			.IsEqual("fr-be,fr-fr");
		AssertThat(string.Join(",", Engine_ConsoleLanguage.Cultures(new Engine_ConsoleLanguage.Console(99, 250)))).IsEqual("");
	}

	private const string Cultures =
		"en-uk\tGUI_SCREEN_OPTIONS_LANGUAGE_EN_UK\tnull\r\n" +
		"en-us\tGUI_SCREEN_OPTIONS_LANGUAGE_EN_US\ten-uk\r\n" +
		"ru\tGUI_SCREEN_OPTIONS_LANGUAGE_RU\ten-uk\r\n" +
		"ru-ru\tGUI_SCREEN_OPTIONS_LANGUAGE_RU_RU\tru\r\n" +
		"cs-cz\tGUI_SCREEN_OPTIONS_LANGUAGE_CS_CZ\ten-uk\r\n";

	[TestCase]
	public void ARussianConsolePicksRussianWhereTheDiscShipsIt()
	{
		Dictionary<string, string?> cultures = Engine_GameCulture.ParseCultures(Cultures);
		IReadOnlyList<string> both = Engine_GameCulture.InstalledCultures(new[] { "en-uk", "ru-ru", "cs-cz" }, cultures);
		IReadOnlyList<string> english = Engine_GameCulture.InstalledCultures(new[] { "en-uk" }, cultures);

		AssertThat(Engine_GameCulture.Choose(cultures, both, both, Engine_ConsoleLanguage.Cultures(Russian))).IsEqual("ru-ru");
		AssertThat(Engine_GameCulture.Choose(cultures, english, english, Engine_ConsoleLanguage.Cultures(Russian))).IsEqual("en-uk");
		AssertThat(Engine_GameCulture.Choose(
			cultures, both, both, Engine_ConsoleLanguage.Cultures(Engine_ConsoleLanguage.English))).IsEqual("en-uk");
		AssertThat(Engine_GameCulture.Choose(
			cultures, both, both, Engine_ConsoleLanguage.Cultures(Engine_ConsoleLanguage.Resolve("cs", null)))).IsEqual("cs-cz");
	}

	[TestCase]
	public void TheInstallsCultureFollowsTheStatedConsole()
	{
		string root = Path.Combine(Path.GetTempPath(), "refii-console-language-" + Guid.NewGuid().ToString("N"));
		try
		{
			string language = Path.Combine(root, "data", "language");
			foreach (string culture in new[] { "en-uk", "ru-ru" })
			{
				Directory.CreateDirectory(Path.Combine(language, culture, "text"));
			}

			File.WriteAllBytes(
				Path.Combine(language, "cultures.txt"),
				new byte[] { 0xFE, 0xFF }.Concat(Encoding.BigEndianUnicode.GetBytes(Cultures)).ToArray());

			Engine_GameCulture.ResetForTests();
			Engine_GameCulture.UseInstall(root);
			AssertThat(Engine_GameCulture.Current).IsEqual("en-uk");

			Engine_ConsoleLanguage.UseForTests(Russian);
			Engine_GameCulture.ResetForTests();
			Engine_GameCulture.UseInstall(root);
			AssertThat(Engine_GameCulture.Current).IsEqual("ru-ru");
		}
		finally
		{
			Engine_ConsoleLanguage.UseForTests(null);
			Engine_GameCulture.ResetForTests();
			if (Directory.Exists(root))
			{
				Directory.Delete(root, true);
			}
		}
	}
	[TestCase]
	public void OnlyAPickedLanguageIsAChoice()
	{
		foreach (string? setting in new[] { null, "", " ", "system", "System", "12" })
		{
			AssertThat(Engine_ConsoleLanguage.ChosenLanguage(setting)).OverrideFailureMessage($"setting '{setting}'").IsEqual("");
		}

		AssertThat(Engine_ConsoleLanguage.ChosenLanguage("ru")).IsEqual("ru");
		AssertThat(Engine_ConsoleLanguage.ChosenLanguage("en")).IsEqual("en");
		AssertThat(Engine_ConsoleLanguage.ChosenLanguage("zh-TW")).IsEqual("zh");
	}

	/// <summary>Rows of Fable 3's own file: language id, locale id, code, display name, fallback.</summary>
	private const string ConsoleCultures =
		"; FORMAT\r\n\r\n" +
		"1\tnull\ten-uk\tGUI_SCREEN_OPTIONS_LANGUAGE_EN_UK\tnull\r\n" +
		"null\tnull\tzh-cht\tGUI_SCREEN_OPTIONS_LANGUAGE_ZH_CHT\ten-uk\r\n" +
		"null\tnull\tcz\tGUI_SCREEN_OPTIONS_LANGUAGE_CZ\ten-uk\r\n" +
		"null\tnull\tru\tGUI_SCREEN_OPTIONS_LANGUAGE_RU\ten-uk\r\n" +
		"null\tnull\tde\tGUI_SCREEN_OPTIONS_LANGUAGE_DE\ten-uk\r\n" +
		"8\t34\tzh-tw\tGUI_SCREEN_OPTIONS_LANGUAGE_ZH_CHT\tzh-cht\r\n" +
		"null\tnull\ten-us\tGUI_SCREEN_OPTIONS_LANGUAGE_EN_US\ten-uk\r\n" +
		"3\tnull\tde-de\tGUI_SCREEN_OPTIONS_LANGUAGE_DE_DE\tde\r\n" +
		"12\tnull\tru-ru\tGUI_SCREEN_OPTIONS_LANGUAGE_RU_RU\tru\r\n" +
		"null\t9\tcs-cz\tGUI_SCREEN_OPTIONS_LANGUAGE_CS_CZ\tcz\r\n";

	/// <summary>
	/// A picked language outranks the one stored in the profile only where the disc ships it, on
	/// either game's file; "same as this device" never does, whatever the system's language is.
	/// </summary>
	[TestCase]
	public void APickedLanguageComesBeforeTheStoredOneWhereTheDiscShipsIt()
	{
		foreach ((string file, string table) in new[] { ("cultures.txt", Cultures), ("cultures.loc", ConsoleCultures) })
		{
			string root = Path.Combine(Path.GetTempPath(), "refii-language-choice-" + Guid.NewGuid().ToString("N"));
			try
			{
				string language = Path.Combine(root, "data", "language");
				foreach (string culture in new[] { "en-uk", "ru-ru", "cs-cz", "zh-cht" })
				{
					Directory.CreateDirectory(Path.Combine(language, culture, "text"));
				}

				File.WriteAllBytes(
					Path.Combine(language, file),
					new byte[] { 0xFE, 0xFF }.Concat(Encoding.BigEndianUnicode.GetBytes(table)).ToArray());

				AssertThat(Stated("ru", "en_US", root)).OverrideFailureMessage(file).IsEqual("--language_over_profile=true");
				AssertThat(Stated("cs", "en_US", root)).OverrideFailureMessage(file).IsEqual("--language_over_profile=true");
				AssertThat(Stated("en", "ru_RU", root)).OverrideFailureMessage(file).IsEqual("--language_over_profile=true");
				AssertThat(Stated("de", "en_US", root)).OverrideFailureMessage(file).IsEqual("--language_over_profile=false");
				AssertThat(Stated("system", "ru_RU", root)).OverrideFailureMessage(file).IsEqual("--language_over_profile=false");
				AssertThat(Stated("system", "en_US", root)).OverrideFailureMessage(file).IsEqual("--language_over_profile=false");
				AssertThat(Stated("ru", "en_US", root + "-absent")).OverrideFailureMessage(file).IsEqual("--language_over_profile=false");
				if (file == "cultures.loc")
				{
					AssertThat(Stated("zh-TW", "en_US", root)).IsEqual("--language_over_profile=true");
				}
			}
			finally
			{
				Engine_ConsoleLanguage.UseForTests(null);
				if (Directory.Exists(root))
				{
					Directory.Delete(root, true);
				}
			}
		}
	}

	private static string Stated(string setting, string systemLocale, string gameDirectory)
	{
		Engine_ConsoleLanguage.UseForTests(
			Engine_ConsoleLanguage.Resolve(setting, systemLocale), Engine_ConsoleLanguage.ChosenLanguage(setting));
		return HostBridge.StatedArguments(gameDirectory).Single(a => a.StartsWith("--language_over_profile", StringComparison.Ordinal));
	}

	/// <summary>
	/// The switch the host states is the one both games' hooks define, and both hook the read of
	/// the stored language in both builds.
	/// </summary>
	[TestCase]
	public void BothGamesPassTheStoredLanguageOverOnTheHostsWord()
	{
		string root = AppContext.BaseDirectory;
		while (!File.Exists(Path.Combine(root, "Fable3", "versions", "Fable3", "refiii_config.toml")))
		{
			root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException("repo root not found");
		}

		string flag = Engine_ConsoleLanguage.ProfileArgument(true).Split('=')[0].TrimStart('-');
		// The shared runtime defines the setting (scope `language`, name `over_profile`) and answers the game code.
		string settings = File.ReadAllText(Path.Combine(root, "src/runtime/src/core/payload_settings.cpp"));
		AssertThat(settings.Contains("rex::SettingOwner(\"language\")", StringComparison.Ordinal) &&
				   settings.Contains("REX_SETTING(bool, over_profile, false,", StringComparison.Ordinal) &&
				   settings.Contains($"refii_bridge_setting_{flag}(void)", StringComparison.Ordinal))
			.OverrideFailureMessage("the runtime does not define " + flag).IsTrue();
		foreach ((string source, string hook, string[] rows) in new[]
				 {
					 ("Fable2/src/vfs/src/hooks/language_current_stated.cpp", "rex_Languages_ApplyStored", new[]
					 {
						 "Fable2/versions/Fable2TU1/refii_config.toml|0x82383D10",
						 "Fable2/versions/Fable2/refii_config.toml|0x82374D58",
					 }),
					 ("Fable3/src/hooks/src/game_state_hooks.cpp", "rex_Cultures_ApplyStored", new[]
					 {
						 "Fable3/versions/Fable3TU3/refiii_config.toml|0x822EA190",
						 "Fable3/versions/Fable3/refiii_config.toml|0x822E9EE0",
					 }),
				 })
		{
			string text = File.ReadAllText(Path.Combine(root, source));
			int body = text.IndexOf($"REX_EXTERN({hook}) {{", StringComparison.Ordinal);
			AssertThat(body >= 0 && text.IndexOf($"refii_bridge_setting_{flag}()", body, StringComparison.Ordinal) > body)
				.OverrideFailureMessage(source + " does not ask " + flag).IsTrue();
			foreach (string row in rows)
			{
				string[] parts = row.Split('|');
				AssertThat(File.ReadAllText(Path.Combine(root, parts[0])).Contains($"{parts[1]} = {{ name = \"{hook}\" }}", StringComparison.Ordinal))
					.OverrideFailureMessage(parts[0] + " does not bind " + hook).IsTrue();
			}
		}
	}
}
