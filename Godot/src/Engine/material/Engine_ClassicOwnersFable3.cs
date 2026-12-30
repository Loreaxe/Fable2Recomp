using System;
using System.Runtime.CompilerServices;
using Godot;
using Refii.Lighting;

namespace Refii.Models;

/// <summary>
/// Gives every Fable 3 placement its row of <see cref="Engine_ClassicOwnerRows"/>: the ambient of a
/// probe-lit draw (AMB2), and the sphere a Fresnel material's distance is measured from.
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
/// KNOWN GAPS: the title eases a moving owner's sample over 30 frames (`sub_82227558`), here it
/// steps every two metres; the lights it folds into a second harmonic set (g_DynamicSHConstants)
/// are not fed.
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
    }

    /// <summary>On a classic material: its <see cref="Reads"/>.</summary>
    public static readonly StringName ReadsMeta = "xenos_owner_reads";

    /// <summary>What a mesh of <paramref name="globalLightingMode"/> reads with this material.</summary>
    public static Reads For(byte globalLightingMode, int ambient, bool fresnel) =>
        (globalLightingMode == 1 && ambient == 2 ? Reads.Ambient : Reads.None) | (fresnel ? Reads.Sphere : Reads.None);

    private sealed class State
    {
        public ulong MeshId;
        public Reads Reads;
        public int Row, Rows;
        public Vector3[]? Sample;
        public Vector4 Sphere;
        public bool Hooked;
    }

    private static readonly ConditionalWeakTable<GeometryInstance3D, State> States = new();

    /// <summary>Placements holding rows, for the log.</summary>
    public static int Count { get; private set; }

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
        int rows = copies > 1 && sample is not null && sample.Length == copies * Engine_ClassicOwnerRows.Harmonics ? copies : 1;
        if (!swapped && state.Row != 0 && state.Rows == rows && Same(sample, state.Sample))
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
        for (int r = 0; r < rows; r++)
        {
            Engine_ClassicOwnerRows.Write(state.Row + r,
                sample is null ? default : sample.AsSpan(r * Engine_ClassicOwnerRows.Harmonics, Engine_ClassicOwnerRows.Harmonics),
                state.Sphere);
        }
        state.Sample = sample;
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

    private static bool Same(Vector3[]? a, Vector3[]? b) =>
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
