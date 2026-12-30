namespace Refii.Models;

/// <summary>
/// Where the far-tree card stages (<see cref="Engine_ClassicBillboards"/>) declare their own
/// constants: g_TreeBillboardUVData, g_ViewMatrix (three rows), g_ProjMatrix (four) and
/// g_ControlPointWeightingData in the vertex stage, the fade and the brightness factor in the pixel
/// stage; -1 for one a title's stages have not.
/// </summary>
internal readonly record struct Engine_ClassicCardRegisters(int Uv, int View, int Clip, int Weighting, int Fade, int Brightness)
{
    private static readonly Engine_ClassicCardRegisters Fable2 = new(113, 115, 72, 114, 29, 31);

    /// <summary>
    /// Fable 3's, from the constant tables of its pair. The weighting is written into the stage as
    /// numbers. The pixel stage divides the picture by its coverage and has no factor of its own, so
    /// the picture is taken at the colour as it is. At Fable 2's registers the cards had no view and
    /// no projection, and no distant tree was drawn.
    /// </summary>
    private static readonly Engine_ClassicCardRegisters Fable3 = new(114, 100, 96, -1, 30, -1);

    public static Engine_ClassicCardRegisters Active => Engine_ClassicTokensFable3.Active ? Fable3 : Fable2;
}
