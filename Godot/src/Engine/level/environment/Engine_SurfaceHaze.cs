using System;
using System.Collections.Generic;
using Godot;
using Refii.Core;
using Refii.Lighting;

namespace Refii.Level;

/// <summary>
/// <c>surface_haze</c>: whose colours the Modern look's haze lays over the ground, buildings, trees and people.
/// "modern", the default, is the restyled sky's table with the distance rules of fable_atmosphere.gdshaderinc,
/// untouched. "game" gives surfaces a table of their own, filled by the game's formula from the same theme, and
/// leaves those rules out for them. "game_daylight" is the same haze, brighter by what Modern adds to the sun.
/// </summary>
/// <remarks>
/// One global float carries the choice (<see cref="LevelGlobal"/>): 0 is the Modern haze, above 0 the game's at that
/// brightness. The sky, the water (FABLE_ATMOSPHERE_SKY_HAZE) and what glass reflects never read the second table.
/// "game_daylight" is there because Modern's daylight sun is <see cref="Engine_LevelLighting.ModernBaseDaylightSunBoost"/>
/// times the theme's: the game's haze at its own brightness stands darker against that ground than it does in the game.
/// </remarks>
public static class Engine_SurfaceHaze
{
    /// <summary>The refii.toml setting.</summary>
    public const string Key = "surface_haze";

    public const string ModernValue = "modern";
    public const string GameValue = "game";
    public const string DaylightValue = "game_daylight";

    /// <summary>The surfaces' in-scatter table and the choice, both declared in project.godot.</summary>
    public const string TableGlobal = "atmos_surface_inscatter";

    /// <inheritdoc cref="TableGlobal"/>
    public const string LevelGlobal = "fable_surface_haze";

    /// <summary>The define of a shader that keeps the sky's own haze: the water.</summary>
    public const string SkyHazeDefine = "FABLE_ATMOSPHERE_SKY_HAZE";

    public enum Look
    {
        Modern,
        Game,
        GameDaylight,
    }

    /// <summary>The key's value; anything unknown is <see cref="Look.Modern"/>. Pure.</summary>
    public static Look Parse(string value) => value.Trim().Trim('"').ToLowerInvariant() switch
    {
        GameValue => Look.Game,
        DaylightValue => Look.GameDaylight,
        _ => Look.Modern,
    };

    /// <summary>The look the values ask for; unset is Modern. Pure.</summary>
    public static Look Wanted(IReadOnlyDictionary<string, string> values) =>
        Parse(Engine_RefiiConfig.String(values, Key, ModernValue));

    /// <summary>
    /// What <see cref="LevelGlobal"/> takes: 0 for the Modern haze, and outside the modern model, whose haze is the
    /// game's already; else the brightness of the game's haze, 1 being the game's own. Pure.
    /// </summary>
    public static float LevelFor(Look look, bool modernModel, bool hasSky, float sunElevationY) =>
        !modernModel || look == Look.Modern ? 0f
        : look == Look.Game ? 1f
        : Engine_LevelLighting.ComputeModernDaylightSunBoost(modernModel, hasSky, sunElevationY);

    /// <summary>The surfaces' table: the game's in-scatter by the cosine to the sun, never the restyled one. Pure.</summary>
    /// <remarks>
    /// A light straight overhead (Fable 3's midnight) stands at 90 degrees for the game: <c>sub_82295468</c> measures
    /// it against the x axis then, because its own projection has no length. <see cref="Engine_SkyAtmosphere"/>
    /// answers 0 there, reddened as at sunset; the Modern sky keeps that, the game's haze must not.
    /// </remarks>
    public static float[] Table(AtmosphereState state)
    {
        if (MathF.Abs(state.SunDirection[2] - 1f) < Engine_SkyAtmosphere.Epsilon)
        {
            state = CopyForTable(state);
            Engine_SkyAtmosphere.SetSunElevation(state, MathF.PI / 2f);
        }

        return Engine_SkyAtmosphere.BuildInScatterLut(state, modernSky: false);
    }

    /// <summary>What the in-scatter reads, in a state of its own: the shared one also feeds the sky.</summary>
    private static AtmosphereState CopyForTable(AtmosphereState from)
    {
        var copy = new AtmosphereState { LutBiasPlusHalf = from.LutBiasPlusHalf };
        from.SunDirection.CopyTo(copy.SunDirection, 0);
        from.BetaRayleigh.CopyTo(copy.BetaRayleigh, 0);
        from.BetaMie.CopyTo(copy.BetaMie, 0);
        from.LutBetaRayleighPhase.CopyTo(copy.LutBetaRayleighPhase, 0);
        from.LutBetaMiePhase.CopyTo(copy.LutBetaMiePhase, 0);
        from.LutScale.CopyTo(copy.LutScale, 0);
        from.LutColourA.CopyTo(copy.LutColourA, 0);
        from.LutColourB.CopyTo(copy.LutColourB, 0);
        return copy;
    }

    private static readonly object Gate = new();
    private static readonly Engine_LastWritten<float> LastLevel = new();
    private static int _checkedGen = -1;
    private static Look _look;
    private static ImageTexture? _texture;
    private static byte[]? _bytes;
    private static AtmosphereState? _state;
    private static bool _hasSky;

    private static Look Chosen()
    {
        Engine_RefiiConfig.PollReload();
        int gen = Engine_Switches.Generation;
        if (gen != _checkedGen)
        {
            _checkedGen = gen;
            try
            {
                _look = Wanted(Engine_RefiiConfig.Read(out _));
            }
            catch (Exception)
            {
                _look = Look.Modern;
            }
        }

        return _look;
    }

    /// <summary>
    /// The atmosphere's hook (<c>Engine_SkyEnvironment.ApplyAtmosphereGlobals</c>). The first call binds the table
    /// whatever the choice, so Direct3D 12 never samples a null texture; after that it is only filled while in use.
    /// </summary>
    internal static void Publish(AtmosphereState state, bool hasSky)
    {
        if (Engine_AppRoot.IsTestHost)
        {
            return;
        }

        lock (Gate)
        {
            _state = state;
            _hasSky = hasSky;

            // The state's sun is the guest's vector, z up, and of length one (Engine_SkyFrame.Normalise).
            float level = LevelFor(Chosen(), Engine_LightingFrame.ModernModel, hasSky, state.SunDirection[2]);
            if (level > 0f || _texture is null)
            {
                Fill(state);
            }

            LastLevel.Set(LevelGlobal, level);
        }
    }

    /// <summary>Applies a changed setting at once: the clock may stand still.</summary>
    internal static void Refresh()
    {
        AtmosphereState? state;
        bool hasSky;
        lock (Gate)
        {
            state = _state;
            hasSky = _hasSky;
        }

        if (state is not null)
        {
            Publish(state, hasSky);
        }
    }

    private static void Fill(AtmosphereState state)
    {
        float[] table = Table(state);
        _bytes ??= new byte[table.Length * sizeof(float)];
        Buffer.BlockCopy(table, 0, _bytes, 0, _bytes.Length);
        if (_texture is not null)
        {
            Refii.Textures.Engine_TextureUpload.UpdateFromData(
                _texture, Engine_SkyAtmosphere.LutWidth, 1, false, Image.Format.Rgbaf, _bytes);
            return;
        }

        Image initial = Image.CreateFromData(Engine_SkyAtmosphere.LutWidth, 1, false, Image.Format.Rgbaf, _bytes);
        _texture = Refii.Textures.Engine_TextureUpload.CreateTexture(initial);
        Refii.Textures.Engine_TextureUpload.RetireTransientImage(initial);
        RenderingServer.GlobalShaderParameterSet(TableGlobal, _texture);
    }
}
