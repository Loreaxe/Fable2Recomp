using System;
using System.Runtime.CompilerServices;
using Godot;
using Refii.Lighting;

namespace Refii.Models;

/// <summary>
/// Gives every Fable 3 placement its row of <see cref="Engine_ClassicOwnerRows"/>: the ambient of a
/// probe-lit draw (AMB2), the baked lamps around it and the highlights of two of them, and the sphere a Fresnel material's distance is measured from.
/// </summary>
/// <remarks>
/// THE TITLE'S RULE. Only a mesh of GlobalLightingMode 1 takes a sample (`sub_82210AE0`
/// 0x82210B70, `sub_82C9FE58` 0x82C9FEE0..0x82C9FF18); mode 0 draws the same AMB2 pair with zeros.
/// The sample is the probe cell's at the owner's position, blended with the cell's neighbours
/// (`sub_821C22B0`, LightProbeField.SampleCells), and where no cell holds the owner it keeps the
/// last one. The nine coefficients go to the registers as they are.
///
/// Each material says for itself what it reads (<see cref="Reads"/>), so a composite or a body
/// variant built from other meshes' surfaces needs nothing more.
///
/// WHERE AND WHEN. The title samples at the centre of the model's box (owner+0x140, `sub_82213CD0`)
/// and folds the lamps at the centre of its sphere (owner+0x70). While an owner moves it takes the
/// whole sample every frame (`sub_821C21D8`). Only one that has stood for more than a frame goes
/// through the ease (`sub_82227558`: a tenth of a new sample at a time, thirty times, then nothing),
/// and since the place no longer changes that ends where it began: there is nothing to copy. Here a
/// moving owner is sampled every <see cref="Step"/>, both at its sphere's centre.
///
/// KNOWN GAPS: a placed prop's ambient is sampled at its origin, because it is stored before its model
/// is read; a primitive of a mesh group shares its group's lamps in the title, and here has its own.
/// </remarks>
public static class Engine_ClassicOwnersFable3
{
    /// <summary>What a material reads of its owner's row.</summary>
    [Flags]
    public enum Reads
    {
        None = 0,
        Ambient = 1,
        Sphere = 2,
        Specular = 4,
    }

    /// <summary>How far an owner moves, in metres, before it is lit again.</summary>
    public const float Step = 0.25f;

    /// <summary>The rows are this title's and in use.</summary>
    public static bool Active => Engine_ClassicMaterial.Active && Engine_ClassicTokensFable3.Active;

    /// <summary>On a classic material: its <see cref="Reads"/>.</summary>
    public static readonly StringName ReadsMeta = "xenos_owner_reads";

    /// <summary>What a mesh of <paramref name="globalLightingMode"/> reads with this material.</summary>
    public static Reads For(byte globalLightingMode, int ambient, bool fresnel, bool specular = false) =>
        (globalLightingMode == 1 && ambient == 2 ? Reads.Ambient : Reads.None) | (fresnel ? Reads.Sphere : Reads.None) |
        (specular ? Reads.Specular : Reads.None);

    /// <summary>
    /// Whether such a mesh takes the baked lamps. The gate is the ambient's (0x82C89474..0x82C89488;
    /// a group's is its byte +0x105, set for a mode 1 part, `sub_82C8C3E0`).
    /// </summary>
    public static bool TakesLamps(byte globalLightingMode, int ambient) =>
        (For(globalLightingMode, ambient, false) & Reads.Ambient) != 0;

    private sealed class State
    {
        /// <summary>The body's centre for a part drawn beside it (<see cref="Place"/>).</summary>
        public Vector3? Centre;
        public Vector3[]? Lamps;
        public ulong MeshId;
        public Reads Reads;
        public int Row, Rows;
        public Vector3[]? Sample;
        public Vector4[]? Shine;
        public Vector4 Sphere;
        public bool Hooked;
    }

    private static readonly ConditionalWeakTable<GeometryInstance3D, State> States = new();

    /// <summary>Placements holding rows, for the log.</summary>
    public static int Count { get; private set; }

    /// <summary>
    /// The world centre of a node's model, which is where it is lit; its cloth, overlays and the like
    /// take it too (<see cref="Place"/>).
    /// </summary>
    public static Vector3 CentreOf(GeometryInstance3D node) => node is MeshInstance3D { Mesh: { } mesh }
        ? node.GlobalTransform * ModelCentre(SphereOf(mesh)) : node.GlobalPosition;

    /// <summary>States where <paramref name="node"/> is lit, for the next <see cref="Apply"/>.</summary>
    public static void Place(GeometryInstance3D node, Vector3 centre) => States.GetOrCreateValue(node).Centre = centre;

    /// <summary>A sphere's centre in the model's Godot axes: the file's (x, y, z) is Godot's (x, z, -y).</summary>
    private static Vector3 ModelCentre(Vector4 sphere) => new(sphere.X, sphere.Z, -sphere.Y);

    /// <summary>The lamps at each copy's centre, nine colours a copy; null where none reaches any.</summary>
    private static Vector3[]? LampsOf(GeometryInstance3D node, State state, int copies)
    {
        if (Engine_ClassicBakedLamps.Count == 0 || !node.IsInsideTree())
        {
            return null;
        }
        const int each = Engine_ClassicOwnerRows.Harmonics;
        var all = new Vector3[copies * each];
        Transform3D world = node.GlobalTransform;
        Vector3 centre = ModelCentre(state.Sphere);
        MultiMesh? batch = copies > 1 ? (node as MultiMeshInstance3D)?.Multimesh : null;
        int added = 0;
        for (int i = 0; i < copies; i++)
        {
            Vector3 at = batch is not null ? world * (batch.GetInstanceTransform(i) * centre) : state.Centre ?? world * centre;
            added += Engine_ClassicBakedLamps.Gather(Refii.Core.Engine_GuestCoords.GodotToGuest(at), all.AsSpan(i * each, each));
        }
        return added == 0 ? null : all;
    }

    /// <summary>The two lamps each copy's highlights come from, eight rows a copy; null where no copy has any.</summary>
    private static Vector4[]? ShineOf(GeometryInstance3D node, State state, int copies)
    {
        if (Engine_ClassicBakedLamps.Count == 0 || !node.IsInsideTree())
        {
            return null;
        }
        const int each = Engine_ClassicBakedLamps.SpecularRows;
        var all = new Vector4[copies * each];
        Transform3D world = node.GlobalTransform;
        Vector3 centre = ModelCentre(state.Sphere);
        MultiMesh? batch = copies > 1 ? (node as MultiMeshInstance3D)?.Multimesh : null;
        Aabb box = (batch?.Mesh ?? (node as MeshInstance3D)?.Mesh ?? (node as MultiMeshInstance3D)?.Multimesh?.Mesh)?.GetAabb() ?? default;
        int found = 0;
        for (int i = 0; i < copies; i++)
        {
            Transform3D stands = batch is not null ? world * batch.GetInstanceTransform(i) : world;
            Aabb there = stands * box;
            Vector3 low = Refii.Core.Engine_GuestCoords.GodotToGuest(there.Position), high = Refii.Core.Engine_GuestCoords.GodotToGuest(there.End);
            Vector3 at = Refii.Core.Engine_GuestCoords.GodotToGuest(batch is null && state.Centre is { } placed ? placed : stands * centre);
            found += Engine_ClassicBakedLamps.Nearest(at, new Aabb(low.Min(high), (high - low).Abs()), all.AsSpan(i * each, each));
        }
        return found == 0 ? null : all;
    }

    /// <summary>
    /// Applies or refreshes the placement's row; cheap when nothing changed. Main thread, from the
    /// per-instance lighting seam (Engine_ClassicTransfer.Apply).
    /// </summary>
    public static void Apply(GeometryInstance3D node)
    {
        (Mesh? mesh, int copies) = node switch
        {
            MeshInstance3D single => (single.Mesh, 1),
            MultiMeshInstance3D { Multimesh: { } batch } => (batch.Mesh, batch.InstanceCount),
            _ => (null, 0),
        };
        if (mesh is null || copies == 0)
        {
            return;
        }
        State state = States.GetOrCreateValue(node);
        ulong id = mesh.GetInstanceId();
        bool swapped = state.MeshId != id;
        if (swapped || state.Reads == Reads.None)
        {
            state.Reads = ReadsOf(mesh);
            if (state.Reads == Reads.None)
            {
                return;
            }
            state.MeshId = id;
            state.Sphere = SphereOf(mesh);
        }
        else if (copies > 1 && state.Row != 0)
        {
            // A batch does not move and its samples were taken with it.
            return;
        }

        Vector3[]? sample = (state.Reads & Reads.Ambient) != 0
            ? Engine_LevelBakedLighting.HarmonicsOf(node) ?? state.Sample
            : null;
        bool perCopy = copies > 1 && sample is not null && sample.Length == copies * Engine_ClassicOwnerRows.Harmonics;
        Vector3[]? lamps = (state.Reads & Reads.Ambient) != 0 ? LampsOf(node, state, copies) : null;
        Vector4[]? shine = (state.Reads & Reads.Specular) != 0 ? ShineOf(node, state, copies) : null;
        // One lamp near one copy is enough for each to want its own row.
        int rows = perCopy || (copies > 1 && (lamps is not null || shine is not null)) ? copies : 1;
        if (!swapped && state.Row != 0 && state.Rows == rows && Same(sample, state.Sample) && Same(lamps, state.Lamps) && Same(shine, state.Shine))
        {
            return;
        }
        if (state.Row == 0 || state.Rows != rows)
        {
            Release(state);
            state.Row = Engine_ClassicOwnerRows.Acquire(rows);
            state.Rows = rows;
            ++Count;
            if (!state.Hooked)
            {
                state.Hooked = true;
                node.TreeExiting += () => Release(state);
                // A parked region's nodes come back without being lit again.
                node.TreeEntered += () =>
                {
                    if (state.Row == 0)
                    {
                        Apply(node);
                    }
                };
            }
        }
        const int each = Engine_ClassicOwnerRows.Harmonics;
        for (int r = 0; r < rows; r++)
        {
            Engine_ClassicOwnerRows.Write(state.Row + r,
                sample is null ? default : sample.AsSpan(perCopy ? r * each : 0, each),
                state.Sphere,
                lamps is null ? default : lamps.AsSpan(r * each, each),
                shine is null ? default : shine.AsSpan(r * Engine_ClassicBakedLamps.SpecularRows, Engine_ClassicBakedLamps.SpecularRows));
        }
        state.Sample = sample;
        state.Lamps = lamps;
        state.Shine = shine;
        node.SetInstanceShaderParameter(Engine_ClassicOwnerRows.RowUniform, rows > 1 ? -state.Row : state.Row);
    }

    /// <summary>The rows a placement holds, for a reader of its state.</summary>
    public static (int Row, int Rows) RowsOf(GeometryInstance3D node) =>
        States.TryGetValue(node, out State? state) ? (state.Row, state.Rows) : default;

    private static void Release(State state)
    {
        if (state.Row == 0)
        {
            return;
        }
        Engine_ClassicOwnerRows.Release(state.Row, state.Rows);
        state.Row = 0;
        --Count;
    }

    private static bool Same<T>(T[]? a, T[]? b) where T : IEquatable<T> =>
        ReferenceEquals(a, b) || (a is not null && b is not null && a.AsSpan().SequenceEqual(b));

    private static Reads ReadsOf(Mesh mesh)
    {
        Reads reads = Reads.None;
        int surfaces = mesh.GetSurfaceCount();
        for (int s = 0; s < surfaces; s++)
        {
            if (mesh.SurfaceGetMaterial(s) is { } material && material.HasMeta(ReadsMeta))
            {
                reads |= (Reads)material.GetMeta(ReadsMeta).AsInt32();
            }
        }
        return reads;
    }

    /// <summary>The model's sphere in the file's axes; a composite's, which has none, about its box.</summary>
    private static Vector4 SphereOf(Mesh mesh)
    {
        if (mesh.HasMeta(Engine_MdlMesh.BoundSphereMeta) &&
            mesh.GetMeta(Engine_MdlMesh.BoundSphereMeta).AsFloat32Array() is { Length: 4 } s && s[3] > 0f)
        {
            return new Vector4(s[0], s[1], s[2], s[3]);
        }
        Aabb box = mesh.GetAabb();
        Vector3 centre = box.GetCenter();
        // Godot model (x, y, z) is the file's (x, -z, y).
        return new Vector4(centre.X, -centre.Z, centre.Y, box.Size.Length() * 0.5f);
    }
}
