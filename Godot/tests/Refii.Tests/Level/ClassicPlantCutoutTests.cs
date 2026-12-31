using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Refii.Models;
using static GdUnit4.Assertions;

namespace Refii.Tests.Level;

/// <summary>The alpha a ground plant's pixel must reach in each title.</summary>
[TestSuite]
public class ClassicPlantCutoutTests
{
    [TestCase(true, 0x20, 150)]
    [TestCase(true, 0xA0, 150)]
    [TestCase(false, 0x20, 128)]
    public void APixelMustBeAboveTheTitlesReference(bool fable3, int flags, int reference)
    {
        float threshold = Engine_ClassicPlantCutout.Threshold(fable3, flags);
        AssertThat(reference / 255f < threshold).IsTrue();
        AssertThat((reference + 1) / 255f >= threshold).IsTrue();
    }

    [TestCase]
    public void TwoTilesCoverWhatTheTitlesTwoSamplesDo()
    {
        // Two samples a pixel: 0.5 and 1.0, each less an eighth of the pixel's offset.
        int[] offsets = { 3, 1, 0, 2 };
        for (int alpha = 129; alpha <= 255; alpha++)
        {
            float a = alpha / 255f;
            int title = offsets.Sum(o => (a >= 0.5f - o * 0.125f ? 1 : 0) + (a >= 1f - o * 0.125f ? 1 : 0));
            for (int tile = 0; tile < 4; tile++)
            {
                int ours = Pixels(tile * 2, 0).Count(p => a >= Engine_ClassicPlantCutout.CoverageThreshold(p.X, p.Y));
                AssertThat(ours).IsEqual(title);
            }
        }
    }

    private static IEnumerable<(int X, int Y)> Pixels(int left, int top) =>
        from x in Enumerable.Range(left, 4) from y in Enumerable.Range(top, 2) select (x, y);
}
