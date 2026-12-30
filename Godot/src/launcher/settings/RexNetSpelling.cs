using System;
using System.Collections.Generic;
using System.Text;

namespace Refii.Launcher.Core;

/// <summary>
/// The two spellings of the RexNet settings in one config file. <c>rexnet = false</c> is ReXGlue 0.10's and
/// the launcher's; <c>rexnet.enabled = false</c> and a <c>[rexnet]</c> table are 0.16's, which a player may
/// have written by hand. One TOML file cannot hold both: the game then reads none of it. The launcher reads
/// and writes the old spelling only, so it takes the new one over into it before it looks at a file or
/// changes one. Any "off" wins. The game does the same at its start with a file that holds both
/// (src/runtime/src/core/config_file.cpp, MergeRexNetSpellings).
/// </summary>
public static class RexNetSpelling
{
    private const string Switch = "rexnet";

    private readonly record struct Line(string Text, string Name, string Value, bool Old, bool Header);

    /// <summary>The text with every RexNet setting in the old spelling, all other lines byte for byte. Unchanged when it has no new spelling, or a form this does not know.</summary>
    public static string Merge(string text)
    {
        int firstTable = -1;
        if (Read(text, ref firstTable) is not { } lines)
        {
            return text;
        }

        bool on = true;
        bool any = false;
        var old = new HashSet<string>(StringComparer.Ordinal);
        foreach (Line line in lines)
        {
            any |= line.Header || (line.Name.Length != 0 && !line.Old);
            if (line.Old && !old.Add(line.Name) && line.Name == Switch)
            {
                any = true;
            }

            on &= line.Name != Switch || SaysOn(line.Value);
        }

        if (!any)
        {
            return text;
        }

        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var above = new StringBuilder();
        var fromTable = new StringBuilder();
        var below = new StringBuilder();
        var placed = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < lines.Count; i++)
        {
            Line line = lines[i];
            bool inTables = firstTable >= 0 && i >= firstTable;
            if (line.Header)
            {
                continue;
            }

            if (line.Name.Length == 0)
            {
                (inTables ? below : above).Append(line.Text);
                continue;
            }

            if ((!line.Old && old.Contains(line.Name)) || !placed.Add(line.Name))
            {
                continue;
            }

            string stated;
            if (line.Name == Switch && SaysOn(line.Value) != on)
            {
                int comment = line.Value.IndexOf('#');
                stated = Switch + " = " + (on ? "true" : "false") + (comment < 0 ? newline : " " + line.Value[comment..]);
            }
            else
            {
                stated = line.Old ? line.Text : line.Name + " =" + line.Value;
            }

            (inTables ? fromTable : above).Append(stated).Append(stated.EndsWith('\n') ? string.Empty : newline);
        }

        return above.Append(fromTable).Append(below).ToString();
    }

    /// <summary>Null when the text has a form this does not know.</summary>
    private static List<Line>? Read(string text, ref int firstTable)
    {
        // A string over several lines may hold anything.
        if (text.Contains("\"\"\"", StringComparison.Ordinal) || text.Contains("'''", StringComparison.Ordinal))
        {
            return null;
        }

        var lines = new List<Line>();
        string table = string.Empty;
        for (int at = 0; at < text.Length;)
        {
            int end = text.IndexOf('\n', at);
            string raw = end < 0 ? text[at..] : text[at..(end + 1)];
            at += raw.Length;
            string content = raw.TrimStart('\uFEFF').Trim();
            int equals = content.IndexOf('=');
            if (content.StartsWith('['))
            {
                if (firstTable < 0)
                {
                    firstTable = lines.Count;
                }

                int close = content.IndexOf(']');
                table = content.StartsWith("[[", StringComparison.Ordinal) || close < 0 ? "?" : PlainKey(content[1..close]) ?? "?";
                if (table.StartsWith(Switch + ".", StringComparison.Ordinal))
                {
                    return null;
                }

                lines.Add(new Line(raw, string.Empty, string.Empty, false, table == Switch));
                continue;
            }

            string key = string.Empty;
            if (content.Length != 0 && content[0] != '#' && equals >= 0)
            {
                string? plain = PlainKey(content[..equals]);
                if (table == Switch)
                {
                    if (plain is null || plain.Contains('.'))
                    {
                        return null;
                    }

                    key = Switch + "." + plain;
                }
                else if (table.Length == 0)
                {
                    key = plain ?? string.Empty;
                }
            }

            bool old = key == Switch || key.StartsWith(Switch + "_", StringComparison.Ordinal);
            if (!old && !key.StartsWith(Switch + ".", StringComparison.Ordinal))
            {
                lines.Add(new Line(raw, string.Empty, string.Empty, false, false));
                continue;
            }

            string name = key == Switch + ".enabled" ? Switch : old ? key : Switch + "_" + key[(Switch.Length + 1)..];
            string value = raw[(raw.IndexOf('=') + 1)..];
            if (name.Contains('.') || value.TrimStart().StartsWith('{') || value.TrimStart().StartsWith('['))
            {
                return null;
            }

            lines.Add(new Line(raw, name, value, old, false));
        }

        return lines;
    }

    /// <summary>A key with its parts trimmed and out of their quotes, or null when it is no plain one.</summary>
    private static string? PlainKey(string text)
    {
        string[] parts = text.Split('.');
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i].Trim();
            if (part.Length >= 2 && part[0] is ('"' or '\'') && part[^1] == part[0])
            {
                part = part[1..^1];
            }

            if (part.Length == 0)
            {
                return null;
            }

            foreach (char c in part)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))
                {
                    return null;
                }
            }

            parts[i] = part;
        }

        return string.Join('.', parts);
    }

    /// <summary>On only when it plainly says so. A value nobody can read is an "off".</summary>
    private static bool SaysOn(string value)
    {
        int comment = value.IndexOf('#');
        value = (comment < 0 ? value : value[..comment]).Trim();
        if (value.Length >= 2 && value[0] is ('"' or '\'') && value[^1] == value[0])
        {
            value = value[1..^1];
        }

        return value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
    }
}
