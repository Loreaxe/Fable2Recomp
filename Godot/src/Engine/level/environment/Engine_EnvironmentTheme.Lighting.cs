using System;
using System.Collections.Generic;
using Refii.Gdb;

namespace Refii.Level;

public static partial class Engine_EnvironmentTheme
{

        /// <summary>The keyframe times of one day set for sky/fog extraction, sorted.</summary>
        public static List<float> DaySetTimes(IReadOnlyList<byte[]> gdbs, uint daySetHash) =>
            Refii.Lighting.Engine_LightingTheme.DaySetTimes(gdbs, daySetHash);

    /// <summary>The tone mapping one theme record states, by its record hash — see
    /// <see cref="Extractor.ExtractToneMapRecord"/>.</summary>
    public static bool TryExtractToneMapRecord(IReadOnlyList<byte[]> gdbs, uint recordHash, out ToneMapTheme theme)
    {
        theme = new ToneMapTheme();
        var extractor = Extractor.Create(gdbs);
        return extractor is not null && extractor.ExtractToneMapRecord(recordHash, theme);
    }

    /// <summary>
    /// The tone mapping ONE Fable 3 theme states at a time of day — the <c>.envtheme</c> a
    /// pushed map id resolves to (<see cref="Engine_EnvThemeFile.TryMapTheme"/>), evaluated at
    /// <paramref name="time"/> alone. Only the parameters the theme itself keyframes are marked
    /// present (<c>Block.IsStated</c>), so a fold over the chain's own tone map leaves the rest
    /// alone, as the guest's <c>sub_82228D38</c> does for a parameter a layer does not state.
    /// </summary>
    public static bool TryExtractToneMapEnvTheme(Engine_EnvThemeFile file, float time, ToneMapTheme theme)
    {
        for (int i = 0; i < ToneMapTheme.ParamCount; i++)
        {
            theme.Present[i] = false;
        }

        return Extractor.ApplyEnvThemeToneMap(Engine_EnvThemeFile.Evaluate(new[] { file }, time), time, theme);
    }

    /// <summary>
    /// The tone mapping of ONE painted day set, by its record hash: only what the theme standing at the
    /// time states itself, to be folded over the level's own (<see cref="FoldPaintedToneMap"/>).
    /// </summary>
    public static bool TryExtractToneMap(
        IReadOnlyList<byte[]> gdbs, float targetTime, uint daySetHash, out ToneMapTheme theme)
    {
        theme = new ToneMapTheme();
        var extractor = Extractor.Create(gdbs);
        if (extractor is null)
        {
            return false;
        }

        extractor.TargetTime = targetTime;
        return extractor.ExtractToneMapPainted(daySetHash, theme);
    }

    /// <summary>
    /// A painted layer's tone mapping folded into <paramref name="into"/> by its weight, a straight line
    /// per field as <c>sub_82197938</c> mixes all of the theme's values. Unstated fields keep the base.
    /// </summary>
    public static void FoldPaintedToneMap(ToneMapTheme into, ToneMapTheme painted, float weight)
    {
        float w = System.Math.Clamp(weight, 0f, 1f);
        for (int i = 0; i < ToneMapTheme.ParamCount; i++)
        {
            if (painted.Present[i])
            {
                into.V[i] += (painted.V[i] - into.V[i]) * w;
                into.Present[i] = true;
                into.HasAny = true;
            }
        }
    }

    private static readonly (System.Func<CloudLayerTheme, bool> Has, System.Action<CloudLayerTheme> Mark,
        System.Func<CloudLayerTheme, float> Get, System.Action<CloudLayerTheme, float> Set)[] CloudFields =
    {
        (l => l.HasTransparency, l => l.HasTransparency = true, l => l.Transparency, (l, v) => l.Transparency = v),
        (l => l.HasPosition, l => l.HasPosition = true, l => l.PositionX, (l, v) => l.PositionX = v),
        (l => l.HasPosition, l => l.HasPosition = true, l => l.PositionY, (l, v) => l.PositionY = v),
        (l => l.HasSize, l => l.HasSize = true, l => l.SizeX, (l, v) => l.SizeX = v),
        (l => l.HasSize, l => l.HasSize = true, l => l.SizeY, (l, v) => l.SizeY = v),
        (l => l.HasTextureScale, l => l.HasTextureScale = true, l => l.TextureScaleX, (l, v) => l.TextureScaleX = v),
        (l => l.HasTextureScale, l => l.HasTextureScale = true, l => l.TextureScaleY, (l, v) => l.TextureScaleY = v),
        (l => l.HasVelocity, l => l.HasVelocity = true, l => l.VelocityX, (l, v) => l.VelocityX = v),
        (l => l.HasVelocity, l => l.HasVelocity = true, l => l.VelocityY, (l, v) => l.VelocityY = v),
        (l => l.HasHeight, l => l.HasHeight = true, l => l.Height, (l, v) => l.Height = v),
        (l => l.HasBrightness, l => l.HasBrightness = true, l => l.Brightness, (l, v) => l.Brightness = v),
        (l => l.HasAmbient, l => l.HasAmbient = true, l => l.AmbientLight, (l, v) => l.AmbientLight = v),
        (l => l.HasNormalStrength, l => l.HasNormalStrength = true, l => l.NormalStrength, (l, v) => l.NormalStrength = v),
        (l => l.HasTranslucencyStrength, l => l.HasTranslucencyStrength = true,
            l => l.TranslucencyStrength, (l, v) => l.TranslucencyStrength = v),
    };

    /// <summary>
    /// Clouds nothing is stated of yet. One flag covers both axes of a pair, so an axis a painted set does
    /// not state is marked here by not being a number, and the level's own stands.
    /// </summary>
    public static CloudTheme UnstatedClouds()
    {
        var theme = new CloudTheme();
        foreach (CloudLayerTheme layer in theme.Layers)
        {
            layer.PositionX = layer.PositionY = layer.SizeX = layer.SizeY = float.NaN;
            layer.TextureScaleX = layer.TextureScaleY = layer.VelocityX = layer.VelocityY = float.NaN;
        }

        return theme;
    }

    /// <summary>
    /// A painted layer's clouds folded into <paramref name="into"/> by its weight, field by field like
    /// <see cref="FoldPaintedToneMap"/>. A cloud layer only the painted set states fades in from clear in
    /// its own shape, and the density map changes at half weight, as the sky's textures do.
    /// </summary>
    public static void FoldPaintedClouds(CloudTheme into, CloudTheme painted, float weight)
    {
        float w = System.Math.Clamp(weight, 0f, 1f);
        if (w <= 0f || !painted.HasAny)
        {
            return;
        }

        into.HasAny = true;
        into.LayerCount = 0;
        for (int i = 0; i < into.Layers.Length; i++)
        {
            CloudLayerTheme to = into.Layers[i];
            CloudLayerTheme from = painted.Layers[i];
            if (from.Enabled)
            {
                for (int f = 0; f < CloudFields.Length; f++)
                {
                    var field = CloudFields[f];
                    if (!field.Has(from) || !float.IsFinite(field.Get(from)))
                    {
                        continue;
                    }

                    float a = (to.Enabled || f == 0) && float.IsFinite(field.Get(to)) ? field.Get(to) : field.Get(from);
                    field.Set(to, a + ((field.Get(from) - a) * w));
                }

                foreach (var field in CloudFields)
                {
                    if (field.Has(from))
                    {
                        field.Mark(to);
                    }
                }

                if (from.HasDensityMap && (w >= 0.5f || !to.HasDensityMap))
                {
                    to.HasDensityMap = true;
                    to.DensityMapHash = from.DensityMapHash;
                }

                to.Enabled = true;
            }

            into.LayerCount += to.Enabled ? 1 : 0;
        }
    }

    public static bool TryExtractToneMap(IReadOnlyList<byte[]> gdbs, out ToneMapTheme theme) =>
        TryExtractToneMap(gdbs, 0.5f, out theme);

    public static bool TryExtractToneMap(
        IReadOnlyList<byte[]> gdbs, float targetTime, out ToneMapTheme theme)
    {
        theme = new ToneMapTheme();
        var extractor = Extractor.Create(gdbs);
        if (extractor is null)
        {
            return false;
        }

        extractor.TargetTime = targetTime;
        return extractor.ExtractToneMap(theme);
    }

}
