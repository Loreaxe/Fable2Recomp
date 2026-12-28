using System;
using System.IO;

namespace Refii.Tests;

/// <summary>
/// The player's own game files, for the tests that read them: in <c>assets/&lt;title&gt;/game</c> or a packaged
/// install under <c>out/package</c>, in any folder above the test assembly. Null where there are none.
/// </summary>
internal static class ShippedGameFiles
{
    /// <summary>The title's game folder (the one that holds <c>data</c>).</summary>
    public static string? GameFolder(string title) =>
        Find(title, "data") is { } data ? Path.GetDirectoryName(data) : null;

    /// <summary>A file or folder below the title's game folder, e.g. <c>"data", "Globals", "globals.gdb"</c>.</summary>
    public static string? Find(string title, params string[] below)
    {
        string wanted = Path.Combine("assets", title, "game", Path.Combine(below));
        for (string? at = AppContext.BaseDirectory; at is not null; at = Path.GetDirectoryName(at))
        {
            string direct = Path.Combine(at, wanted);
            if (Path.Exists(direct))
            {
                return direct;
            }

            string packages = Path.Combine(at, "out", "package");
            if (!Directory.Exists(packages))
            {
                continue;
            }

            foreach (string package in Directory.EnumerateDirectories(packages))
            {
                string packaged = Path.Combine(package, wanted);
                if (Path.Exists(packaged))
                {
                    return packaged;
                }
            }
        }

        return null;
    }
}
