using System;
using System.Collections.Generic;
using Godot;

namespace Refii.Lighting;

/// <summary>
/// A region's baked lamps, carried in its own tree so that they come and go with it. The values are
/// exported because a region is packed and instanced again before it is shown.
/// </summary>
public partial class Engine_ClassicBakedLampSet : Node3D
{
    public const string NodeName = "ClassicBakedLamps";
    private const int Stride = 12;

    /// <summary>Per lamp, in this node's axes: position, colour x intensity, range, 1 for a spot, its direction, its cosine.</summary>
    [Export] public float[] Values { get; set; } = Array.Empty<float>();

    /// <summary>The set of <paramref name="lights"/>' baked lamps, or null when there are none.</summary>
    public static Engine_ClassicBakedLampSet? Of(IReadOnlyList<Engine_LevelLights.ResolvedLightInstance> lights)
    {
        var values = new List<float>();
        foreach (Engine_LevelLights.ResolvedLightInstance item in lights)
        {
            Engine_LevelLights.LightPlacement light = item.Light;
            if (!light.Baked || !light.Active)
            {
                continue;
            }
            Vector3 at = item.Transform.Origin, colour = light.ColourLinear * light.Intensity;
            // A spot shines along its dummy's global +Z (Engine_ClassicPlacedLights).
            Vector3 along = item.Transform.Basis.Z.Normalized();
            bool spot = light.Type == Engine_LevelLights.LightTypeSpot;
            ReadOnlySpan<float> lamp =
            [
                at.X, at.Y, at.Z, colour.X, colour.Y, colour.Z, light.Range, spot ? 1f : 0f,
                along.X, along.Y, along.Z, spot ? MathF.Cos(light.HalfAngleRadians) : -1f,
            ];
            values.AddRange(lamp);
        }
        return values.Count == 0 ? null : new Engine_ClassicBakedLampSet { Name = NodeName, Values = values.ToArray() };
    }

    public override void _EnterTree()
    {
        Transform3D world = GlobalTransform;
        float[] v = Values;
        var lamps = new Engine_ClassicBakedLamps.Lamp[v.Length / Stride];
        for (int i = 0; i < lamps.Length; i++)
        {
            int o = i * Stride;
            Vector3 along = (world.Basis * new Vector3(v[o + 8], v[o + 9], v[o + 10])).Normalized();
            lamps[i] = new Engine_ClassicBakedLamps.Lamp(
                Refii.Core.Engine_GuestCoords.GodotToGuest(world * new Vector3(v[o], v[o + 1], v[o + 2])),
                new Vector3(v[o + 3], v[o + 4], v[o + 5]), v[o + 6], v[o + 7] != 0f,
                Refii.Core.Engine_GuestCoords.GodotToGuest(along), v[o + 11]);
        }
        Engine_ClassicBakedLamps.Register(this, lamps);
    }

    public override void _ExitTree() => Engine_ClassicBakedLamps.Remove(this);
}
