using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Refii.Core;

/// <summary>
/// What a player set for the runtime itself, under the full names the runtime's SDK gives it
/// (<c>gpu.xenos.texture_cache_memory_limit_soft</c>). For a start argument of ours, which would win over it.
/// </summary>
/// <remarks>
/// The launcher's own reader (<see cref="Refii.Launcher.Core.RuntimeConfig.ReadValues"/>) knows the flat names it
/// writes. The SDK reads the same file as TOML, where one name has many forms: <c>a.b.c = 1</c>, <c>[a.b]</c> or
/// <c>[a]</c> above the rest of it, <c>a = { b.c = 1 }</c>, each part in quotes or not.
/// </remarks>
public static class Engine_GuestSettings
{
	/// <summary>Every value of a config file by its full name; empty where there is no such file.</summary>
	public static Dictionary<string, string> ReadFile(string path) =>
		path.Length != 0 && File.Exists(path) ? Parse(File.ReadAllText(path)) : new Dictionary<string, string>(StringComparer.Ordinal);

	/// <summary>The environment variable the SDK reads a setting from: <c>REX_</c>, capitals, and _ for each dot. Pure.</summary>
	public static string EnvironmentName(string name) => "REX_" + name.Replace('.', '_').ToUpperInvariant();

	/// <summary>
	/// Every value of a TOML text by its full name, strings without their quotes. Arrays are left out, as the SDK
	/// leaves them out. A line that is no TOML is passed over. Pure.
	/// </summary>
	public static Dictionary<string, string> Parse(string text)
	{
		var values = new Dictionary<string, string>(StringComparer.Ordinal);
		new Reader(text, values).Read();
		return values;
	}

	private sealed class Reader(string text, Dictionary<string, string> values)
	{
		private int _at;

		private char Now => _at < text.Length ? text[_at] : '\0';

		private bool Ended => _at >= text.Length;

		public void Read()
		{
			string? table = string.Empty; // null inside an array of tables
			while (true)
			{
				SkipSpace(lines: true);
				if (Ended)
				{
					return;
				}
				if (Now == '[')
				{
					_at++;
					bool array = Now == '[';
					_at += array ? 1 : 0;
					string? name = Key();
					table = array || name is null || Now != ']' ? null : name;
				}
				else if (Key() is { } name && Now == '=')
				{
					_at++;
					Value(table is null ? null : Join(table, name));
				}
				while (!Ended && Now != '\n')
				{
					_at++;
				}
			}
		}

		private static string Join(string table, string name) => table.Length == 0 ? name : table + "." + name;

		/// <summary>A name of one or more parts, joined with dots, up to what follows it. Null when there is none.</summary>
		private string? Key()
		{
			var name = new StringBuilder();
			while (true)
			{
				SkipSpace(lines: false);
				int before = name.Length;
				if (Now is '"' or '\'')
				{
					name.Append(Text());
				}
				else
				{
					while (char.IsAsciiLetterOrDigit(Now) || Now is '_' or '-')
					{
						name.Append(text[_at++]);
					}
				}
				if (name.Length == before)
				{
					return null;
				}
				SkipSpace(lines: false);
				if (Now != '.')
				{
					return name.ToString();
				}
				name.Append('.');
				_at++;
			}
		}

		private void Value(string? name)
		{
			SkipSpace(lines: false);
			string value;
			if (Now is '"' or '\'')
			{
				value = Text();
			}
			else if (Now == '{')
			{
				_at++;
				while (true)
				{
					SkipSpace(lines: true);
					if (Now == ',')
					{
						_at++;
						continue;
					}
					if (Now == '}' || Key() is not { } inner || Now != '=')
					{
						_at += Now == '}' ? 1 : 0;
						return;
					}
					_at++;
					Value(name is null ? null : Join(name, inner));
				}
			}
			else if (Now == '[')
			{
				_at++;
				while (true)
				{
					SkipSpace(lines: true);
					if (Ended || Now == ']')
					{
						_at++;
						return;
					}
					if (Now is ',' or '}')
					{
						_at++;
						continue;
					}
					Value(null);
				}
			}
			else
			{
				int from = _at;
				while (!Ended && Now is not ('\n' or '#' or ',' or '}' or ']'))
				{
					_at++;
				}
				value = text[from.._at].Trim();
			}
			if (name is not null)
			{
				values[name] = value;
			}
		}

		/// <summary>A string in one of TOML's four kinds of quotes; the place is on the first quote.</summary>
		private string Text()
		{
			char quote = Now;
			int marks = string.CompareOrdinal(text, _at, new string(quote, 3), 0, 3) == 0 ? 3 : 1;
			string end = new(quote, marks);
			_at += marks;
			var read = new StringBuilder();
			while (!Ended && string.CompareOrdinal(text, _at, end, 0, marks) != 0 && (marks == 3 || Now != '\n'))
			{
				if (Now == '\\' && quote == '"' && _at + 1 < text.Length)
				{
					_at++;
					read.Append(Now switch { 't' => '\t', 'n' => '\n', 'r' => '\r', char other => other });
				}
				else
				{
					read.Append(Now);
				}
				_at++;
			}
			_at = Math.Min(text.Length, _at + (Now == quote ? marks : 0));
			return read.ToString();
		}

		private void SkipSpace(bool lines)
		{
			while (!Ended)
			{
				if (Now is ' ' or '\t' or '\r' or '\uFEFF' || (lines && Now == '\n'))
				{
					_at++;
				}
				else if (lines && Now == '#')
				{
					while (!Ended && Now != '\n')
					{
						_at++;
					}
				}
				else
				{
					return;
				}
			}
		}
	}
}
