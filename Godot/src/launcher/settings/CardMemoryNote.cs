using System.Collections.Generic;
using System.Globalization;
using Godot;
using Refii.ClassicWindow;
using Refii.Core;
using Refii.Game;
using Refii.Lighting;
using Refii.Textures;

namespace Refii.Launcher.Core;

/// <summary>
/// The line under the look for a graphics card that may be too small for it, with what to choose
/// instead. It only tells: nothing is changed and nothing is held back.
/// </summary>
/// <remarks>All its numbers, and which of them are estimates, are in <see cref="Engine_CardMemoryFigures"/>.</remarks>
public static class CardMemoryNote
{
    /// <summary>The note for these settings on this card, or null: it fits, or the card's size is not known. Pure.</summary>
    /// <param name="title">The game that is chosen.</param>
    /// <param name="values">The settings, as they are in the panel or in a config file.</param>
    /// <param name="cardMegabytes"><see cref="Engine_VideoMemory.Megabytes"/>.</param>
    /// <param name="screen">The screen's size, for a window as large as it; zero when not known.</param>
    public static string? For(
        Engine_Title title, IReadOnlyDictionary<string, string> values, int cardMegabytes, Vector2I screen = default)
    {
        if (cardMegabytes <= 0)
        {
            return null;
        }

        Engine_CardMemoryFigures.Session session = Session(title, values, cardMegabytes, screen, out Vector2I size);
        Engine_CardMemoryFigures.Figure need = Engine_CardMemoryFigures.Need(session);
        if (need.Megabytes <= cardMegabytes - Engine_CardMemoryFigures.DesktopMegabytes)
        {
            return null;
        }

        string instead = session.Classic ? "choose Modern (Fable)"
            : session.Traced ? "turn Path Tracing off"
            : session.Enlarged && session.Level != TextureBudgetLevel.Small ? "set Texture Size to Small"
            : "choose the Low preset or a smaller resolution";
        string card = $"Your card has {Gigabytes(cardMegabytes)} GB.";
        string why = title == Engine_Title.Fable3 && !need.Measured
            ? $"{card} Fable 3 needs less than Fable 2, but how much has not been measured yet."
            : $"{title.Name} needs about {Gigabytes(need.Megabytes)} GB at {size.X}x{size.Y}" +
                $"{(need.Measured ? string.Empty : " (an estimate)")}. {card}";
        return $"This may be too much for your graphics card. {why} " +
            $"If things go missing or the picture stutters, {instead}.";
    }

    private static Engine_CardMemoryFigures.Session Session(
        Engine_Title title, IReadOnlyDictionary<string, string> values, int cardMegabytes, Vector2I screen, out Vector2I size)
    {
        bool classic = Engine_ClassicWindow.Enabled(Engine_RefiiConfig.Bool(values, Engine_ClassicWindow.Key, false), title);

        // As the game reads them. In a window larger than the chosen size the scene keeps to that size,
        // unless it is to match the window.
        GameWindowSettings window = GameWindowSettings.FromValues(values, title.ConfigFileName);
        bool fills = screen.X > 0 && screen.Y > 0 && (window.Fullscreen || window.Borderless || window.MatchWindowResolution);
        Vector2I drawn = fills ? screen : window.Size;
        size = window.MatchWindowResolution ? drawn : window.Size;

        return new Engine_CardMemoryFigures.Session(
            title,
            classic,
            Rests: classic && Engine_SceneTextureRest.Rests(
                Engine_RefiiConfig.String(values, Engine_SceneTextureRest.Key, "auto"), cardMegabytes),
            Traced: !classic && Engine_RayTracing.Settings.FromValues(values).PathTracing &&
                Engine_RendererMode.RayTracingAllowedFor(values, title),
            Enlarged: Engine_RefiiConfig.Bool(values, "texture_upscaling_enabled", true),
            Level: Engine_TextureBudget.Resolve(
                Engine_RefiiConfig.String(values, Engine_TextureBudget.Key, "auto"), cardMegabytes, classic),
            ScenePixels: (long)((double)size.X * size.Y * window.RenderScale * window.RenderScale),
            WindowPixels: (long)drawn.X * drawn.Y);
    }

    private static string Gigabytes(int megabytes) =>
        (megabytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture);
}
