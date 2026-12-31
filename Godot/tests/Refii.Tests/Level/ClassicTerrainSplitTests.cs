namespace Refii.Tests;

using GdUnit4;
using Refii.Level;
using static GdUnit4.Assertions;

/// <summary>The ground's cells are split as the title's tessellator splits them.</summary>
[TestSuite]
public class ClassicTerrainSplitTests
{
    [TestCase]
    public void EveryDiagonalRunsOutwardsFromTheMiddle()
    {
        const int cells = 16, edge = cells + 1, first = 1000;
        var indices = new int[(cells * cells * 6) + 5];
        AssertThat(Engine_ClassicTerrain.QuadrantTriangles(indices, 5, first, cells)).IsEqual(indices.Length);
        for (int cell = 0; cell < cells * cells; cell++)
        {
            int x = cell % cells, y = cell / cells, corners = 0;
            float area = 0f;
            for (int t = 0; t < 2; t++)
            {
                int seen = 0;
                var px = new int[3];
                var py = new int[3];
                for (int i = 0; i < 3; i++)
                {
                    int v = indices[5 + (cell * 6) + (t * 3) + i] - first;
                    px[i] = (v % edge) - x;
                    py[i] = (v / edge) - y;
                    seen |= 1 << (px[i] + (2 * py[i]));
                }
                // Both triangles of a cell hold the diagonal's two ends.
                corners = t == 0 ? seen : corners & seen;
                int twice = ((px[1] - px[0]) * (py[2] - py[0])) - ((px[2] - px[0]) * (py[1] - py[0]));
                AssertThat(twice).OverrideFailureMessage($"cell {x},{y} triangle {t} is wound the other way").IsEqual(-1);
                area += -twice / 2f;
            }
            bool rising = corners == ((1 << 0) | (1 << 3));
            AssertThat(rising || corners == ((1 << 1) | (1 << 2))).IsTrue();
            AssertThat(rising).OverrideFailureMessage($"cell {x},{y}").IsEqual((x < 8) == (y < 8));
            AssertThat(area).IsEqual(1f);
        }
    }
}
