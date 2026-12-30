namespace Refii.Models;

/// <summary>
/// The sun cascades' numbers in the running title (<see cref="Engine_ClassicShadows"/> cites where
/// each title states them). Plain values, no engine object.
/// </summary>
public static class Engine_ClassicCascades
{
    /// <summary>A cascade's map, square: 1024, Fable 3's 512.</summary>
    public static int MapSize => Engine_ClassicTokensFable3.Active ? 512 : 1024;

    /// <summary>Fable 3: the shadow light's L+336, which its cascades and their ranges are scaled by. The feed states it each frame.</summary>
    public static float RangeScale { get; set; } = 1f;

    private static readonly (float Extent, float Back, float Forward)[] Fable2 =
    {
        (15f, 100f, 10f),
        (35f, 120f, 25f),
    };

    private static readonly (float Extent, float Back, float Forward)[] Fable3 =
    {
        (15f, 150f, 10f),
        (35f, 150f, 25f),
    };

    /// <summary>Cascade <paramref name="k"/>'s extent, back and forward distances.</summary>
    public static (float Extent, float Back, float Forward) Placement(int k)
    {
        if (!Engine_ClassicTokensFable3.Active)
        {
            return Fable2[k];
        }
        (float extent, float back, float forward) = Fable3[k];
        float scale = RangeScale > 0f ? RangeScale : 1f;
        return (extent * scale, back * scale, forward * scale);
    }
}
