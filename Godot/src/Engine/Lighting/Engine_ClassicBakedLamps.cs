using System;
using System.Collections.Generic;
using Godot;

namespace Refii.Lighting;

/// <summary>
/// The lamps Fable 3 bakes into its lightmaps, folded into nine harmonics for whatever takes no
/// lightmap: characters, creatures and loose props (g_DynamicSHConstants).
/// </summary>
/// <remarks>
/// WHICH LAMPS. A light whose component states <c>BakedLight</c> (light + 343) never enters the
/// light manager (`sub_821F3980`), so no draw lights with it per pixel. The scene keeps it beside
/// the movable primitives its box touches (`sub_82CD2610`), and a mesh of GlobalLightingMode 1 adds
/// those up at its own bounding sphere's centre each time it is drawn (`sub_82C9FF28`; a mesh group,
/// `CPrimitiveInstanceMeshGroup_vf2`). Nearly every placed light of the game is one.
///
/// THE SUM (`sub_8221E138`, `sub_82222490`): a lamp's colour, falling off linearly to its range and
/// for a spot by its cone, times the harmonic basis of the direction to it, times the band's weight.
/// The weights are the basis constants with the cosine lobe already in: pi, 2 pi / 3, pi / 4
/// (`sub_83207B28`). A lamp dimmer than 0.003 in every channel is left out. Such a light has no
/// flicker and no fade by distance: its frame update returns at once (`CPrimitiveInstanceLight_vf24`).
/// The box test needs no copy here: a lamp that fails it is out of range and adds nothing.
///
/// THE SPECULAR (g_SpecularLights, STSP). A surface with a specular map also takes the highlight of
/// two of them, lightmapped or not: of the lamps whose box touches the owner's, the two nearest to its
/// sphere's centre (`sub_82CA1BD8`), each stating itself (`sub_82C8BDC0` a point, `sub_82C87038` a spot;
/// `sub_82C9FFF8` the empty slot). <see cref="Nearest"/> writes the eight rows as they do. A spot's box
/// is taken as its whole range's here, which can let in one that shines past the owner.
///
/// Deviations, stated: a lamp that a script switches keeps its authored state, and one that is
/// also SpriteOnly, which the title would still fold, is not read at all.
/// </remarks>
public static class Engine_ClassicBakedLamps
{
    public const int Harmonics = LightProbeField.ShCoefficients;

    /// <summary>Below this in every channel a lamp is not added.</summary>
    public const float Threshold = 0.003f;

    /// <summary>One lamp in the guest's axes; <paramref name="Direction"/> is the way a spot shines.</summary>
    public readonly record struct Lamp(
        Vector3 Position, Vector3 Colour, float Range, bool Spot, Vector3 Direction, float Cos);

    private static readonly Dictionary<Engine_ClassicBakedLampSet, Lamp[]> Sets = new();

    /// <summary>Lamps standing in the tree, for the log.</summary>
    public static int Count { get; private set; }

    internal static void Register(Engine_ClassicBakedLampSet set, Lamp[] lamps)
    {
        Remove(set);
        Sets[set] = lamps;
        Count += lamps.Length;
    }

    internal static void Remove(Engine_ClassicBakedLampSet set)
    {
        if (Sets.Remove(set, out Lamp[]? lamps))
        {
            Count -= lamps.Length;
        }
    }

    /// <summary>
    /// The lamps reaching <paramref name="centre"/> (guest axes) as nine colours in
    /// <paramref name="into"/>, which is cleared first; returns how many were added. Main thread.
    /// </summary>
    public static int Gather(Vector3 centre, Span<Vector3> into)
    {
        into[..Harmonics].Clear();
        int added = 0;
        foreach (Lamp[] lamps in Sets.Values)
        {
            foreach (Lamp lamp in lamps)
            {
                added += Add(lamp, centre, into) ? 1 : 0;
            }
        }
        return added;
    }

    /// <summary>Adds one lamp's share at <paramref name="centre"/>; false when it does not count there.</summary>
    public static bool Add(in Lamp lamp, Vector3 centre, Span<Vector3> into)
    {
        Vector3 to = lamp.Position - centre;
        float squared = to.LengthSquared();
        if (lamp.Range <= 0f || squared >= lamp.Range * lamp.Range)
        {
            return false;
        }
        float distance = MathF.Sqrt(squared);
        Vector3 d = distance > 1e-6f ? to / distance : Vector3.Zero;
        float share = 1f - (distance / lamp.Range);
        if (lamp.Spot)
        {
            float open = 1f - lamp.Cos;
            share *= open > 0f ? Math.Clamp((-d.Dot(lamp.Direction) - lamp.Cos) / open, 0f, 1f) : 0f;
        }
        Vector3 colour = lamp.Colour * share;
        if (MathF.Abs(colour.X) < Threshold && MathF.Abs(colour.Y) < Threshold && MathF.Abs(colour.Z) < Threshold)
        {
            return false;
        }
        into[0] += colour * Weights[0];
        into[1] += colour * (Weights[1] * d.Y);
        into[2] += colour * (Weights[2] * d.Z);
        into[3] += colour * (Weights[3] * d.X);
        into[4] += colour * (Weights[4] * d.X * d.Y);
        into[5] += colour * (Weights[5] * d.Y * d.Z);
        into[6] += colour * (Weights[6] * ((3f * d.Z * d.Z) - 1f));
        into[7] += colour * (Weights[7] * d.X * d.Z);
        into[8] += colour * (Weights[8] * ((d.X * d.X) - (d.Y * d.Y)));
        return true;
    }

    /// <summary>The rows of g_SpecularLights.</summary>
    public const int SpecularRows = 8;

    /// <summary>
    /// The two lamps nearest to <paramref name="centre"/> of those whose box touches
    /// <paramref name="box"/> (guest axes) as g_SpecularLights: rows 0 and 1 the positions, 2 and 3 the
    /// colours, 4 the falloff (1, 1, then 1 / range), 5 and 6 the way back up a spot's beam, 7 the cone
    /// (its cosines, then 1 / (1 - cosine)). Returns how many there are; with none the rows are zeros.
    /// </summary>
    public static int Nearest(Vector3 centre, Aabb box, Span<Vector4> into)
    {
        into[..SpecularRows].Clear();
        Lamp first = default, second = default;
        float one = float.MaxValue, two = float.MaxValue;
        foreach (Lamp[] lamps in Sets.Values)
        {
            foreach (Lamp lamp in lamps)
            {
                float squared = lamp.Position.DistanceSquaredTo(centre);
                if (squared >= two || lamp.Range <= 0f || !Touches(lamp, box))
                {
                    continue;
                }
                if (squared < one)
                {
                    (second, two) = (first, one);
                    (first, one) = (lamp, squared);
                }
                else
                {
                    (second, two) = (lamp, squared);
                }
            }
        }
        if (one == float.MaxValue)
        {
            return 0;
        }
        State(first, 0, into);
        if (two == float.MaxValue)
        {
            into[1].W = 1f;
            into[7].Y = -1f;
            into[7].W = 1f;
            return 1;
        }
        State(second, 1, into);
        return 2;
    }

    private static bool Touches(in Lamp lamp, Aabb box)
    {
        Vector3 low = box.Position, high = box.End, at = lamp.Position;
        float r = lamp.Range;
        return at.X + r >= low.X && at.X - r <= high.X && at.Y + r >= low.Y && at.Y - r <= high.Y &&
            at.Z + r >= low.Z && at.Z - r <= high.Z;
    }

    private static void State(in Lamp lamp, int slot, Span<Vector4> into)
    {
        into[slot] = new Vector4(lamp.Position.X, lamp.Position.Y, lamp.Position.Z, 1f);
        into[2 + slot] = new Vector4(lamp.Colour.X, lamp.Colour.Y, lamp.Colour.Z, 0f);
        into[4][slot] = 1f;
        into[4][2 + slot] = 1f / lamp.Range;
        if (lamp.Spot)
        {
            into[5 + slot] = new Vector4(-lamp.Direction.X, -lamp.Direction.Y, -lamp.Direction.Z, 0f);
        }
        into[7][slot] = lamp.Spot ? lamp.Cos : -1f;
        into[7][2 + slot] = lamp.Spot && lamp.Cos < 1f ? 1f / (1f - lamp.Cos) : 1f;
    }

    /// <summary>The basis constants of bands 0, 1 and 2 times the cosine lobe's pi, 2 pi / 3 and pi / 4.</summary>
    internal static readonly float[] Weights = MakeWeights();

    private static float[] MakeWeights()
    {
        double half = 1.0 / (2.0 * Math.Sqrt(Math.PI)), quarter = half * 0.5;
        float zero = (float)(half * Math.PI);
        float one = (float)(half * Math.Sqrt(3.0) * 2.0 * Math.PI / 3.0);
        float two = (float)(half * Math.Sqrt(15.0) * Math.PI / 4.0);
        return new[]
        {
            zero, one, one, one, two, two,
            (float)(quarter * Math.Sqrt(5.0) * Math.PI / 4.0), two,
            (float)(quarter * Math.Sqrt(15.0) * Math.PI / 4.0),
        };
    }
}
