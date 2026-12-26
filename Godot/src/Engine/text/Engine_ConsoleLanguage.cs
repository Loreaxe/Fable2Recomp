using System;
using System.Collections.Generic;

namespace Refii.Text;

/// <summary>
/// The console's language and country as the guest is told them, taken from the player's own
/// system instead of a fixed English console.
///
/// Both games pick their first-boot language from the console: XLip's console list asks
/// `XGetLocale` and then `XTLGetLanguage` (Fable 2 `sub_82BF0610`; Fable 3 disc `sub_82DB3A98`
/// calling `sub_83101098` and `sub_83101008`). Both are title code that reads the console's
/// settings through `ExGetXConfigSetting(3, 14)` (country, one byte) and
/// `ExGetXConfigSetting(3, 9)` (language, accepted from 1 to 12), which the kernel answers from
/// `user_country` and `user_language`. Fable 2 maps the two through tables in its executable
/// (<see cref="Cultures"/>); Fable 3 through the first two columns of
/// <c>language/cultures.loc</c> (12 is ru-ru, 11 pl-pl, 7 ko-kr; locale 9 cs-cz, 16 hu-hu,
/// 29 sk-sk, 34 zh-tw). With both left at 1 and 103 a disc that ships en-uk beside other
/// languages always starts in English.
///
/// The host states the two on the guest's command line (<see cref="GuestArguments"/>), which
/// outranks the config file. A language stored in the profile by the game's own menu comes first, as
/// on a console, unless the player picked one in our setting and the install has it
/// (<see cref="OverridesProfile"/>): the guest's read of the stored one is then passed over
/// (Fable 2 `language_current_stated.cpp`, Fable 3 `game_state_hooks.cpp`) and nothing is written
/// to the profile. An install without the language falls back as on a console.
///
/// No Godot types: <see cref="Resolve"/> is strings and numbers.
/// </summary>
public static class Engine_ConsoleLanguage
{
	/// <summary>The setting: <see cref="FromSystem"/> or a language tag such as <c>ru</c> or <c>zh-TW</c>.</summary>
	public const string Key = "console_language";

	/// <summary>The setting's default: follow the system's language.</summary>
	public const string FromSystem = "system";

	/// <summary>The setting's choices: the system's language, then every language a Fable 2 or Fable 3 disc ships.</summary>
	public const string Choices =
		"system|Same as this device,en|English,fr|Français,de|Deutsch,it|Italiano,es|Español,ru|Русский,"
		+ "pl|Polski,cs|Čeština,sk|Slovenčina,hu|Magyar,ja|日本語,ko|한국어,zh-TW|繁體中文";

	/// <summary>A console's language id (XLanguage, 1 to 12) and country id (XConfig, 1 to 110).</summary>
	public readonly record struct Console(int Language, int Country);

	/// <summary>The console every install was before: English, United States.</summary>
	public static readonly Console English = new(1, 103);

	/// <summary>The console's country ids by ISO code, in id order (the kernel's own country table; 17, 94 and 0 name none).</summary>
	private static readonly string?[] Countries =
	{
		null, "AE", "AL", "AM", "AR", "AT", "AU", "AZ", "BE", "BG", "BH", "BN", "BO",
		"BR", "BY", "BZ", "CA", null, "CH", "CL", "CN", "CO", "CR", "CZ", "DE", "DK",
		"DO", "DZ", "EC", "EE", "EG", "ES", "FI", "FO", "FR", "GB", "GE", "GR", "GT",
		"HK", "HN", "HR", "HU", "ID", "IE", "IL", "IN", "IQ", "IR", "IS", "IT", "JM",
		"JO", "JP", "KE", "KG", "KR", "KW", "KZ", "LB", "LI", "LT", "LU", "LV", "LY",
		"MA", "MC", "MK", "MN", "MO", "MV", "MX", "MY", "NI", "NL", "NO", "NZ", "OM",
		"PA", "PE", "PH", "PK", "PL", "PR", "PT", "PY", "QA", "RO", "RU", "SA", "SE",
		"SG", "SI", "SK", null, "SV", "SY", "TH", "TN", "TR", "TT", "TW", "UA", "US",
		"UY", "UZ", "VE", "VN", "YE", "ZA", "ZW",
	};

	/// <summary>The console's locale id for each country id (the kernel's own table behind `XGetLocale`).</summary>
	private static readonly byte[] LocaleByCountry =
	{
		0, 43, 0, 0, 40, 2, 1, 0, 3, 0, 0, 0, 0, 4, 0, 0, 5, 0, 33, 6, 7, 8, 0,
		9, 13, 10, 0, 0, 0, 0, 0, 31, 11, 0, 12, 35, 0, 14, 0, 15, 0, 0, 16, 0, 18, 42,
		17, 0, 0, 0, 19, 0, 0, 20, 0, 0, 21, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
		0, 0, 22, 0, 0, 23, 25, 24, 0, 0, 0, 0, 0, 26, 0, 27, 0, 0, 0, 37, 41, 32, 28,
		0, 29, 0, 0, 0, 0, 0, 39, 0, 34, 0, 36, 0, 0, 0, 0, 0, 30, 0, 38,
	};

	/// <summary>
	/// XLip's language table, `XTLGetLanguage` to culture: Fable 2 disc `dword_832D5E90`, twelve
	/// rows from index 1. Fable 3's <c>cultures.loc</c> carries the same ids in its first column.
	/// </summary>
	private static readonly string?[] LanguageCultures =
	{
		null, "en-us", "ja-jp", "de-de", "fr-fr", "es-es", "it-it", "ko-kr", "zh-tw", "pt-pt", "zh-cn", "pl-pl", "ru-ru",
	};

	/// <summary>
	/// XLip's locale table, `XGetLocale` to culture: Fable 2 disc `dword_832D5EC8`, indices 0 to
	/// 37; every row not named here is null there. Fable 3's <c>cultures.loc</c> carries the ids it
	/// ships in its second column.
	/// </summary>
	private static readonly Dictionary<int, string> LocaleCultures = new()
	{
		[3] = "fr-be", [7] = "zh-cn", [9] = "cs-cz", [10] = "da-dk", [11] = "fi-fi", [14] = "el-gr",
		[16] = "hu-hu", [21] = "ko-kr", [22] = "es-la", [23] = "nl-nl", [25] = "nb-no", [26] = "pl-pl",
		[29] = "sk-sk", [32] = "sv-se", [34] = "zh-tw", [37] = "ru-ru",
	};

	/// <summary>The country a language is at home in, for a tag without one (<c>ru</c>) or with one that speaks another.</summary>
	private static readonly Dictionary<string, string> HomeCountries = new(StringComparer.Ordinal)
	{
		["en"] = "US", ["ja"] = "JP", ["de"] = "DE", ["fr"] = "FR", ["es"] = "ES", ["it"] = "IT", ["ko"] = "KR",
		["pt"] = "PT", ["pl"] = "PL", ["ru"] = "RU", ["cs"] = "CZ", ["sk"] = "SK", ["hu"] = "HU", ["da"] = "DK",
		["fi"] = "FI", ["el"] = "GR", ["nl"] = "NL", ["nb"] = "NO", ["sv"] = "SE",
	};

	private static readonly object Gate = new();

	private static Console? _active;

	private static string _chosen = string.Empty;

	/// <summary>
	/// The console for a setting and the system's locale. <paramref name="setting"/> is
	/// <see cref="FromSystem"/> (or nothing) to read <paramref name="systemLocale"/>, else a tag of
	/// its own; a tag is a language with an optional script and country, <c>ru_RU</c>, <c>zh-Hant-TW</c>
	/// or <c>cs</c>, with either separator and anything after a '.' or '@' ignored.
	///
	/// The language id is the tag's language when the console has it, else English: Czech,
	/// Hungarian and Slovak never were console languages, and their games are reached by country.
	/// The country is the tag's own, unless the games would read another language from it (an
	/// English system set to the Czech Republic stays English): then, and without one, it is the
	/// language's home country. An unreadable tag is <see cref="English"/>.
	/// </summary>
	public static Console Resolve(string? setting, string? systemLocale)
	{
		string? tag = string.IsNullOrWhiteSpace(setting)
			|| string.Equals(setting.Trim(), FromSystem, StringComparison.OrdinalIgnoreCase)
			? systemLocale
			: setting;
		if (!TrySplit(tag, out string language, out string script, out string country))
		{
			return English;
		}

		bool traditional = script == "HANT" || (script.Length == 0 && country is "TW" or "HK" or "MO");
		int languageId = language == "zh" ? (traditional ? 8 : 10) : Math.Max(1, LanguageId(language));

		int countryId = Array.IndexOf(Countries, country.Length == 0 ? null : country);
		if (countryId > 0 && LocaleCulture(countryId) is { } read && !SameLanguage(read, language))
		{
			countryId = -1;
		}

		if (countryId <= 0)
		{
			string home = language == "zh" ? (traditional ? "TW" : "CN")
				: HomeCountries.TryGetValue(language, out string? found) ? found : "US";
			countryId = Array.IndexOf(Countries, home);
		}

		return new Console(languageId, countryId);
	}

	/// <summary>
	/// The cultures Fable 2's XLip takes from a console, in its order: the locale's row, then the
	/// language's (`sub_82BF0610`: `XGetLocale` at 0x82BF0644, `XTLGetLanguage` at 0x82BF0698).
	/// <see cref="English"/> gives en-us alone.
	/// </summary>
	public static IReadOnlyList<string> Cultures(Console console)
	{
		var cultures = new List<string>();
		if (LocaleCulture(console.Country) is { } locale)
		{
			cultures.Add(locale);
		}

		if (console.Language > 0 && console.Language < LanguageCultures.Length
			&& LanguageCultures[console.Language] is { } language && !cultures.Contains(language))
		{
			cultures.Add(language);
		}

		return cultures;
	}

	/// <summary>The locale id `XGetLocale` answers for a console's country, 0 when it has none.</summary>
	public static int Locale(Console console) =>
		console.Country > 0 && console.Country < LocaleByCountry.Length ? LocaleByCountry[console.Country] : 0;

	/// <summary>The language a setting picks (<c>ru</c>, <c>zh</c>), or empty when it follows the system or cannot be read.</summary>
	public static string ChosenLanguage(string? setting) =>
		!string.IsNullOrWhiteSpace(setting)
		&& !string.Equals(setting.Trim(), FromSystem, StringComparison.OrdinalIgnoreCase)
		&& TrySplit(setting, out string language, out _, out _)
			? language
			: string.Empty;

	/// <summary>
	/// Whether the player's own choice comes before the language stored in the profile: one is
	/// picked, and the install starts in it on <paramref name="console"/>. When the install lacks
	/// it the stored language still counts, instead of the console's English.
	/// </summary>
	public static bool OverridesProfile(string chosen, string? gameDirectory, Console console) =>
		chosen.Length != 0
		&& Engine_GameCulture.FirstBootCulture(gameDirectory, Cultures(console)) is { } culture
		&& SameLanguage(culture, chosen);

	/// <summary>The guest's switch for <see cref="OverridesProfile"/>, defined in both titles' hooks.</summary>
	public static string ProfileArgument(bool overrides) => "--language_over_profile=" + (overrides ? "true" : "false");

	/// <summary>What the host states for the title in <paramref name="gameDirectory"/>: the console, and whether it outranks the profile.</summary>
	public static IReadOnlyList<string> StatedArguments(string? gameDirectory)
	{
		Console console = Active;
		var stated = new List<string>(GuestArguments(console))
		{
			ProfileArgument(OverridesProfile(_chosen, gameDirectory, console)),
		};
		return stated;
	}

	/// <summary>The two settings as the guest's command line takes them; they outrank its config file.</summary>
	public static IReadOnlyList<string> GuestArguments(Console console) => new[]
	{
		"--user_language=" + console.Language.ToString(System.Globalization.CultureInfo.InvariantCulture),
		"--user_country=" + console.Country.ToString(System.Globalization.CultureInfo.InvariantCulture),
	};

	/// <summary>
	/// The console this run states: the title's <see cref="Key"/> setting against the system's
	/// locale, read once. <see cref="English"/> in a test host, where neither is the test's own.
	/// </summary>
	public static Console Active
	{
		get
		{
			lock (Gate)
			{
				return _active ??= ReadActive();
			}
		}
	}

	/// <summary>Sets <see cref="Active"/> and the language picked, or with null has them read again. Tests only.</summary>
	public static void UseForTests(Console? console, string chosen = "")
	{
		lock (Gate)
		{
			_active = console;
			_chosen = chosen;
		}
	}

	private static Console ReadActive()
	{
		if (Refii.Core.Engine_AppRoot.IsAnyTestRunner)
		{
			return English;
		}

		try
		{
			string setting = Refii.Core.Engine_RefiiConfig.String(
				Refii.Core.Engine_RefiiConfig.Read(out _), Key, FromSystem);
			_chosen = ChosenLanguage(setting);
			return Resolve(setting, Godot.OS.GetLocale());
		}
		catch (Exception)
		{
			return English;
		}
	}

	private static string? LocaleCulture(int country)
	{
		if (country <= 0 || country >= LocaleByCountry.Length)
		{
			return null;
		}

		return LocaleCultures.TryGetValue(LocaleByCountry[country], out string? culture) ? culture : null;
	}

	private static int LanguageId(string language)
	{
		for (int id = 1; id < LanguageCultures.Length; ++id)
		{
			if (LanguageCultures[id]!.StartsWith(language + "-", StringComparison.Ordinal))
			{
				return id;
			}
		}

		return 0;
	}

	/// <summary>Whether a culture of the tables (<c>nb-no</c>) is in a tag's language (<c>nb</c>, or <c>no</c>).</summary>
	private static bool SameLanguage(string culture, string language) =>
		culture.StartsWith((language == "no" ? "nb" : language) + "-", StringComparison.Ordinal);

	private static bool TrySplit(string? tag, out string language, out string script, out string country)
	{
		language = script = country = string.Empty;
		if (string.IsNullOrWhiteSpace(tag))
		{
			return false;
		}

		string plain = tag.Trim();
		int cut = plain.IndexOfAny(new[] { '.', '@' });
		if (cut >= 0)
		{
			plain = plain[..cut];
		}

		string[] parts = plain.Split(new[] { '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length == 0 || parts[0].Length is < 2 or > 3 || !IsLetters(parts[0]))
		{
			return false;
		}

		language = parts[0].ToLowerInvariant();
		if (language == "no")
		{
			language = "nb";
		}

		for (int i = 1; i < parts.Length; ++i)
		{
			if (parts[i].Length == 4 && IsLetters(parts[i]) && script.Length == 0)
			{
				script = parts[i].ToUpperInvariant();
			}
			else if (parts[i].Length == 2 && IsLetters(parts[i]) && country.Length == 0)
			{
				country = parts[i].ToUpperInvariant();
			}
		}

		return true;
	}

	private static bool IsLetters(string text)
	{
		foreach (char c in text)
		{
			if (c is not ((>= 'a' and <= 'z') or (>= 'A' and <= 'Z')))
			{
				return false;
			}
		}

		return true;
	}
}
