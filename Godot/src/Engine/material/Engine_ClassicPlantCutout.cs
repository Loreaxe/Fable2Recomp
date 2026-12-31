namespace Refii.Models;

/// <summary>
/// How each title cuts its scatter plants (the repeated family) out of their textures.
/// </summary>
/// <remarks>
/// FABLE 2 (`sub_821FD360`, called by the plant draw `sub_82223C68`): a texture that is a cutout
/// only takes alpha reference 128, function GREATER, with alpha to coverage on at offsets 0x87.
/// The scene has two samples a pixel, so what passes the reference always holds one sample, and the
/// other from 0.625, 0.875, 1.0 or 0.75 by the pixel's place in its 2x2 tile: a blade's soft rim is
/// half there. The emulated picture shows it as tones halfway between the leaf and the sky.
///
/// FABLE 3 (update 3, 0x82231170): reference 150 and no coverage, a hard edge. A block the camera
/// has reached the stated distance of takes Fable 2's rule instead; which distance the block states
/// is not proven, so that change is not modelled and 150 stands for every plant.
///
/// The host draws one sample a pixel here. The two samples become two pixels: neighbours take turns
/// at being the first or the second, and the turn swaps from tile to tile, so over two tiles each of
/// the eight thresholds is met once and the plant covers as much as the title's does. The pattern
/// is fixed to the screen and draws on no random number.
/// </remarks>
internal static class Engine_ClassicPlantCutout
{
    internal const float Fable2Reference = 128f, Fable3Reference = 150f;

    /// <summary>D3DRS_ALPHATOMASKOFFSETS as the title sets it: two bits a pixel of the tile.</summary>
    internal const int CoverageOffsets = 0x87;

    /// <summary>The coverage test in the pixel stage, before its alpha test; a shadow pass has none.</summary>
    internal const string CoverageDefine =
        "#define XR_BEFORE_OUTPUT(c) if ((CAMERA_VISIBLE_LAYERS & XR_SHADOW_PASS_LAYER) == 0u) { " +
        "ivec2 xr_p = ivec2(FRAGCOORD.xy); " +
        "if (((xr_p.x ^ xr_p.y ^ (xr_p.x >> 1) ^ (xr_p.y >> 1)) & 1) != 0) { " +
        "int xr_o = (135 >> (4 * (xr_p.x & 1) + 2 * (xr_p.y & 1))) & 3; " +
        "if ((c).a < 1.0 - float(xr_o) * 0.125) { discard; } } }";

    /// <summary>Whether the texture's flags name it a cutout and nothing else.</summary>
    internal static bool CutoutOnly(int textureFlags) => (textureFlags & 0xA0) == 0x20;

    /// <summary>The alpha a plant's pixel must reach. A texture that is no plain cutout keeps the midpoint.</summary>
    internal static float Threshold(bool fable3, int textureFlags) =>
        fable3 ? (Fable3Reference + 0.5f) / 255f
        : CutoutOnly(textureFlags) ? (Fable2Reference + 0.5f) / 255f
        : 0.5f;

    /// <summary>What <see cref="CoverageDefine"/> asks of the pixel at x, y; zero for a first sample.</summary>
    internal static float CoverageThreshold(int x, int y) =>
        ((x ^ y ^ (x >> 1) ^ (y >> 1)) & 1) == 0
            ? 0f
            : 1f - ((CoverageOffsets >> ((4 * (x & 1)) + (2 * (y & 1)))) & 3) * 0.125f;
}
