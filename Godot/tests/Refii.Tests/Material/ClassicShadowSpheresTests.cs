namespace Refii.Tests.Material;

using GdUnit4;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>The soft shadow at a creature's feet (Engine_ClassicShadowSpheres).</summary>
[TestSuite]
public class ClassicShadowSpheresTests
{
    [TestCase]
    [RequireGodotRuntime]
    public void ASphereStandsWhereEachTitlesStageReadsIt()
    {
        AssertThat(Engine_ClassicShadowSpheres.Registers(false)).IsEqual((31, 46, 47));
        (int sphere, int contrast, int intensity) = Engine_ClassicShadowSpheres.Registers(true);
        AssertThat((sphere, contrast, intensity)).IsEqual((48, 77, 78));

        // None of them is a register every stage of the frame reads, as Fable 2's 47 is in Fable 3.
        var frame = Engine_ClassicRegisters.Fable3.Ps;
        foreach (int register in new[] { sphere, contrast, intensity })
        {
            AssertThat(register).IsNotEqual(frame.OneOverRenderTargetSize);
            AssertThat(register >= frame.LightPositions && register < frame.LightBlockEnd).IsFalse();
        }
    }
}
