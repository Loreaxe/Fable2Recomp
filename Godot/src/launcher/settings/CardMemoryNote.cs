using System;
using System.Collections.Generic;
using System.Globalization;
using Refii.ClassicWindow;
using Refii.Core;
using Refii.Lighting;
using Refii.Textures;

namespace Refii.Launcher.Core;

/// <summary>
/// The line under the look for a graphics card that may be too small for it, with what to choose
/// instead. It only tells: nothing is changed and nothing is held back.
/// </summary>
/// <remarks>
/// The needs are the whole process's at 1280x720 in Fable 2, the larger of the two games, on an 8 GB
/// NVIDIA card after four level changes. Measured: <see cref="ModernNeed"/> and
/// <see cref="ClassicNeed"/> at the full texture size. The other sizes and the share of path tracing
/// are estimates until they are measured.
/// </remarks>
public static class CardMemoryNote
{
    /// <summary>What the desktop and other programs hold of a card, in MiB. An estimate.</summary>
    public const int DesktopMegabytes = 500;

    /// <summary>What path tracing needs on top, in MiB. An estimate.</summary>
    public const int PathTracingMegabytes = 1000;

    /// <summary>What Godot's own scene needs, in MiB, in the Modern look; Classic Godot stays below it.</summary>
    public static int ModernNeed(TextureBudgetLevel level) => level switch
    {
        TextureBudgetLevel.Small => 3200,
        TextureBudgetLevel.Medium => 3500,
        _ => 3979,
    };

    /// <summary>What the Classic look needs, in MiB: the game's own picture, and Godot's scene behind it.</summary>
    public static int ClassicNeed(TextureBudgetLevel level) => level switch
    {
        TextureBudgetLevel.Small => 4300,
        TextureBudgetLevel.Medium => 4800,
        _ => 5258,
    };

    /// <summary>The note for these settings on this card, or null: it fits, or the card's size is not known. Pure.</summary>
    /// <param name="values">The settings, as they are in the panel or in a config file.</param>
    /// <param name="cardMegabytes"><see cref="Engine_VideoMemory.Megabytes"/>.</param>
    public static string? For(IReadOnlyDictionary<string, string> values, int cardMegabytes)
    {
        if (cardMegabytes <= 0)
        {
            return null;
        }

        bool classic = Engine_RefiiConfig.Bool(values, Engine_ClassicWindow.Key, false);
        bool traced = !classic && Engine_RayTracing.Settings.FromValues(values).PathTracing &&
            Engine_RendererMode.RayTracingAllowedFor(values, Engine_Title.Fable2);
        TextureBudgetLevel level = Engine_TextureBudget.Resolve(
            Engine_RefiiConfig.String(values, Engine_TextureBudget.Key, "auto"), cardMegabytes, classic);
        // Without the enlarging the textures are about what the small size leaves of them.
        if (!Engine_RefiiConfig.Bool(values, "texture_upscaling_enabled", true))
        {
            level = TextureBudgetLevel.Small;
        }

        int need = classic ? ClassicNeed(level) : ModernNeed(level) + (traced ? PathTracingMegabytes : 0);
        if (need <= cardMegabytes - DesktopMegabytes)
        {
            return null;
        }

        string instead = classic ? "choose Modern (Fable)"
            : traced ? "turn Path Tracing off"
            : level != TextureBudgetLevel.Small ? "set Texture Size to Small"
            : "choose the Low preset and a smaller resolution";
        return $"This may be too much for your graphics card: about {Gigabytes(need)} GB in Fable 2, and more above " +
            $"1280x720. Your card has {Gigabytes(cardMegabytes)} GB. If things go missing or the picture stutters, {instead}.";
    }

    private static string Gigabytes(int megabytes) =>
        (megabytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture);
}
