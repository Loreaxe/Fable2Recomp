namespace Refii.Tests.Material;

using System;
using GdUnit4;
using Godot;
using Refii.Lighting;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>Fable 3's dust storm: the planes' path, their registers, the fog they stand in, the composite's name.</summary>
[TestSuite]
public class ClassicDustFable3Tests
{
    private static bool Near(Vector3 a, Vector3 b) => (a - b).Length() < 1e-4f;

    private static bool Near(float a, float b) => MathF.Abs(a - b) < 1e-4f;

    [TestCase]
    public void TheViewsAxesAreRightUpAndAhead()
    {
        AssertThat(Near(Engine_ClassicDust.InView(Basis.Identity, new Vector3(1f, 2f, -3f)), new Vector3(1f, 2f, 3f))).IsTrue();
        // Looking along -X, ahead is -X and right is -Z.
        Basis turned = new(Vector3.Up, MathF.PI / 2f);
        AssertThat(Near(Engine_ClassicDust.InView(turned, new Vector3(-5f, 0f, -2f)), new Vector3(2f, 0f, 5f))).IsTrue();
    }

    [TestCase]
    public void APlaneStepsTurnsAndWraps()
    {
        Vector3 ahead = new(0f, 0f, 1f);
        AssertThat(Near(Engine_ClassicDust.Move(new Vector3(1f, 2f, 15f), new Vector3(2f, 0f, -5f), ahead), new Vector3(3f, 2f, 10f))).IsTrue();
        // Walking through the nearest plane puts it farthest away; the sides wrap at 35.
        AssertThat(Near(Engine_ClassicDust.Move(new Vector3(34f, 0f, 1f), new Vector3(2f, -1f, -3f), ahead), new Vector3(1f, 34f, 58f))).IsTrue();
        // The last forward vector stands left of the new one after a turn right: the plane goes left with it.
        AssertThat(Near(Engine_ClassicDust.Move(new Vector3(10f, 0f, 20f), Vector3.Zero, new Vector3(-0.1f, 0f, 1f)), new Vector3(8f, 0f, 20f))).IsTrue();
        AssertThat(Engine_ClassicDust.Move(new Vector3(1f, 1f, 1f), new Vector3(float.NaN, 0f, 0f), ahead).IsFinite()).IsTrue();
    }

    [TestCase]
    public void ThePlanesRegistersAreTheTitles()
    {
        var frame = new Engine_ClassicDust.Frame();
        Engine_ClassicDust.Write(frame, 1, new Vector3(7f, 14f, 35f), new Vector2(1f, 2f), 0.5f, new Vector3(1f, 0.5f, 0.2f));
        float[] want = { 2f, 1f, 0.3f, 0.9f, 0.5f, 0.25f, 0.1f, 0.5f };
        for (int i = 0; i < want.Length; i++)
        {
            AssertThat(Near(frame.Rows[8 + i], want[i])).IsTrue();
        }
        AssertThat(Near(frame.Z[1], 35f) && Near(frame.Alpha[1], 0.5f)).IsTrue();
        // In over the nearest 8, out over the last 13.
        Engine_ClassicDust.Write(frame, 0, new Vector3(0f, 0f, 2f), Vector2.One, 1f, Vector3.One);
        AssertThat(Near(frame.Alpha[0], 0.25f)).IsTrue();
        Engine_ClassicDust.Write(frame, 0, new Vector3(0f, 0f, 53.5f), Vector2.One, 1f, Vector3.One);
        AssertThat(Near(frame.Alpha[0], 0.5f)).IsTrue();
    }

    [TestCase]
    public void BeforeTheFogStartsTheDustKeepsItsColour()
    {
        var fog = new float[20];
        fog[12] = 30f;
        (Vector3 inScatter, Vector3 extinction) = Engine_ClassicDust.Fog(fog, Vector3.Right, 30f);
        AssertThat(inScatter).IsEqual(Vector3.One);
        AssertThat(extinction).IsEqual(Vector3.One);
    }

    [TestCase]
    public void TheCompositeIsNamedByTheDust()
    {
        AssertThat(Engine_ClassicPostFable3.CompositeEntry(true, false, false, false)).Contains("_DUSTSTORM0_DUSTSTORM_MODE0_");
        AssertThat(Engine_ClassicPostFable3.CompositeEntry(true, true, false, true, true)).Contains("_DUSTSTORM1_DUSTSTORM_MODE0_");
        AssertThat(Engine_ClassicPostFable3.CompositeEntry(false, false, true, false, true, true)).Contains("_DUSTSTORM1_DUSTSTORM_MODE1_");
        // There is no multiplying dust without dust.
        AssertThat(Engine_ClassicPostFable3.CompositeEntry(true, false, false, false, false, true)).Contains("_DUSTSTORM0_DUSTSTORM_MODE0_");
    }
}
