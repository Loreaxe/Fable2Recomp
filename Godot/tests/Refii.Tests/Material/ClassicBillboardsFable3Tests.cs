namespace Refii.Tests.Material;

using GdUnit4;
using Refii.Core;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>The far-tree cards' own registers by title (Engine_ClassicCardRegisters).</summary>
[TestSuite]
public class ClassicBillboardsFable3Tests
{
    [TestCase]
    public void EachTitlesCardsAreFedWhereItsStagesRead()
    {
        Engine_Title previous = Engine_Title.Active;
        try
        {
            Engine_Title.Active = Engine_Title.Fable2;
            AssertThat(Engine_ClassicCardRegisters.Active ==
                new Engine_ClassicCardRegisters(Uv: 113, View: 115, Clip: 72, Weighting: 114, Fade: 29, Brightness: 31)).IsTrue();
            // Fable 3: c114 is the picture's place there, not the weighting, and nothing undoes 0.25 B.
            Engine_Title.Active = Engine_Title.Fable3;
            AssertThat(Engine_ClassicCardRegisters.Active ==
                new Engine_ClassicCardRegisters(Uv: 114, View: 100, Clip: 96, Weighting: -1, Fade: 30, Brightness: -1)).IsTrue();
        }
        finally
        {
            Engine_Title.Active = previous;
        }
    }
}
