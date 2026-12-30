using System;
using Godot;
using Refii.Core;

namespace Refii.Models;

/// <summary>
/// Fable 3's own theme block, for the parameters <see cref="Engine_ClassicTheme"/> has no Fable 2
/// slot for: the water's waves, extinction and glitter, the dust, and the Fresnel
/// materials' fade. Read once a frame.
/// </summary>
/// <remarks>
/// The block is packed, one parameter behind the other, at the scene's +16; the parameters are
/// registered by name, offset and default (`sub_82C416B8`), and the names below are those. Until a
/// block arrives the values are the title's own defaults.
/// </remarks>
public static class Engine_ClassicThemeFable3
{
    /// <summary>Byte offsets in the block, as the title registers them.</summary>
    public const int OceanWaterHeightOffset = 716, WaterWavesDirection1 = 736, WaterWavesDirection2 = 740,
        WaterWavesSpeed1 = 744, WaterWavesSpeed2 = 748, WaterWavesScale1 = 752, WaterWavesScale2 = 756,
        WaterWavesBlend = 760, WaterExtinctionRed = 764, WaterExtinctionGreen = 768, WaterExtinctionBlue = 772,
        WaterFresnelPower = 776, WaterPerturbation = 780, WaterReflection = 784, WaterDepthFadeStart = 788,
        WaterDepthFadeEnd = 792, WaterGlitterScatter = 796, WaterGlitterStrength = 800, WaterGlitterShininess = 804,
        DustAlpha = 832, DustBrightness = 836, DustMultiply = 840, DustWindSpeed = 844, DustWindDirection = 848,
        DustColour = 880, FresnelScale = 896, FresnelFalloffStart = 900, FresnelFalloffEnd = 904;

    private const int BlockWords = 229;
    private const int Pairs = 8;
    private const int Words = BlockWords + 1 + Pairs * 2;

    /// <summary>The registered defaults of the parameters named above.</summary>
    private static readonly (int Offset, float Value)[] Defaults =
    {
        (OceanWaterHeightOffset, 0f), (WaterWavesDirection1, 0f), (WaterWavesDirection2, 0.25f),
        (WaterWavesSpeed1, 0.1f), (WaterWavesSpeed2, 0.4f), (WaterWavesScale1, 0.25f), (WaterWavesScale2, 1f),
        (WaterWavesBlend, 0.4f), (WaterExtinctionRed, 4f), (WaterExtinctionGreen, 8f), (WaterExtinctionBlue, 10f),
        (WaterFresnelPower, 5f), (WaterPerturbation, 0.5f), (WaterReflection, 1f), (WaterDepthFadeStart, 0.02f),
        (WaterDepthFadeEnd, 4f), (WaterGlitterScatter, 0.1f), (WaterGlitterStrength, 0.1f), (WaterGlitterShininess, 128f),
        (DustAlpha, 0f), (DustBrightness, 1f), (DustMultiply, 0f), (DustWindSpeed, 30f), (DustWindDirection, 1f),
        (DustColour, 0.98f), (DustColour + 4, 0.84f), (DustColour + 8, 0.42f), (DustColour + 12, 1f),
        (FresnelScale, 1f), (FresnelFalloffStart, 100f), (FresnelFalloffEnd, 100f),
        (Engine_ClassicPlantsFable3.TreeMeshTranslucency, 1f), (Engine_ClassicPlantsFable3.TreeBillboardTranslucency, 1f),
    };

    private static readonly float[] _values = Default();
    private static readonly float[] _read = new float[Words];

    /// <summary>Whether this frame carried the block.</summary>
    public static bool Live { get; private set; }

    /// <summary>The block's floats, by word (byte offset / 4).</summary>
    public static ReadOnlySpan<float> Block => _values.AsSpan(0, BlockWords);

    /// <summary>The parameter at byte <paramref name="offset"/>.</summary>
    public static float Param(int offset) => _values[offset / 4];

    /// <summary>Main thread, once a frame.</summary>
    public static void Pump()
    {
        Live = Engine_Title.Active == Engine_Title.Fable3 &&
            Refii.Host.HostBridge.GetClassicFable3Theme(_read) >= Words;
        if (Live)
        {
            _read.CopyTo(_values, 0);
        }
    }

    /// <summary>
    /// The heaviest texture of the Dust Texture list, or 0: `sub_821B1960` asked for one, the pick
    /// every theme texture of the title takes.
    /// </summary>
    public static uint DustTexture => Heaviest(_values.AsSpan(BlockWords));

    /// <summary>The hash of the heaviest of a list's pairs (count, then weight and hash), 0 for an empty one.</summary>
    internal static uint Heaviest(ReadOnlySpan<float> list)
    {
        int count = Math.Min((int)BitConverter.SingleToUInt32Bits(list[0]), Pairs);
        uint hash = 0u;
        float best = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            if (list[1 + i * 2] > best)
            {
                best = list[1 + i * 2];
                hash = BitConverter.SingleToUInt32Bits(list[2 + i * 2]);
            }
        }
        return hash;
    }

    /// <summary>A block of the registered defaults, no dust texture.</summary>
    internal static float[] Default()
    {
        var values = new float[Words];
        foreach ((int offset, float value) in Defaults)
        {
            values[offset / 4] = value;
        }
        return values;
    }
}
