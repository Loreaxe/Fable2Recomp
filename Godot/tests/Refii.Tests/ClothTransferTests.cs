using System;
using System.Buffers.Binary;
using GdUnit4;
using Godot;
using Refii.Lighting;
using Refii.Models;
using Refii.Physics;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// The classic renderer's transfer ambient on a cloth: read from the cloth block's own streams,
/// carried by the cloth's own mesh and lit by its owner's probe sample. The data is written here.
/// </summary>
[TestSuite]
public sealed class ClothTransferTests
{
    private const int Vertices = 3;
    private const int ClustersAt = 8;
    private const int WeightsAt = ClustersAt + (Vertices * 4);

    /// <summary>Order 2, three channels, two clusters, four weights: a cluster is four registers.</summary>
    private static (byte[] Data, MdlInfo Info, MdlClothBlock Block) Model(float lastCluster = 4f)
    {
        var data = new byte[WeightsAt + (Vertices * 16)];
        float[] clusters = { 0f, 4f, lastCluster };
        for (int v = 0; v < Vertices; v++)
        {
            BinaryPrimitives.WriteSingleBigEndian(data.AsSpan(ClustersAt + (v * 4)), clusters[v]);
            for (int j = 0; j < 4; j++)
            {
                BinaryPrimitives.WriteSingleBigEndian(data.AsSpan(WeightsAt + (v * 16) + (j * 4)), v + (j * 0.25f));
            }
        }

        var info = new MdlInfo { ShDescriptor = new uint[] { 2, 3, 2, 4, 1 }, ShProbeData = new float[2 * 5 * 3 * 4] };
        var block = new MdlClothBlock
        {
            SimVertexCount = Vertices, PositionWOffset = ClustersAt, RawVertexOffset = WeightsAt,
        };
        return (data, info, block);
    }

    private static ClothAsset Triangle(bool transfer)
    {
        var asset = new ClothAsset
        {
            BindPos = new[] { new PhysVec4(0f, 0f, 0f, 1f), new PhysVec4(1f, 0f, 0f, 1f), new PhysVec4(0f, 1f, 0f, 1f) },
            Indices = new ushort[] { 0, 1, 2 },
            Uvs = new float[] { 0f, 0f, 1f, 0f, 0f, 1f },
        };
        if (transfer)
        {
            (byte[] data, MdlInfo info, MdlClothBlock block) = Model();
            AssertThat(Engine_MdlTransfer.TryRawCloth(data, info, block, out float[] weights, out float[] clusters)).IsTrue();
            asset.TransferWeights = weights;
            asset.TransferClusters = clusters;
            asset.TransferDescriptor = Array.ConvertAll(info.ShDescriptor, v => (int)v);
            asset.TransferTable = info.ShProbeData;
        }

        return asset;
    }

    /// <summary>The front of a triangle is the side its corners run clockwise on; its light falls there.</summary>
    [TestCase]
    public void AClothsNormalsPointOutOfItsFront()
    {
        ClothAsset asset = Triangle(transfer: false);
        ClothInstance cloth = ClothInstance.Create();
        cloth.Bind(asset);
        Engine_ClothSolver.ComputeNormals(cloth, asset.BindPos);
        for (int v = 0; v < Vertices; v++)
        {
            AssertThat(cloth.VertexNormals[v].X).IsEqual(0f);
            AssertThat(cloth.VertexNormals[v].Y).IsEqual(0f);
            AssertThat(cloth.VertexNormals[v].Z).IsEqual(-1f);
        }
    }

    [TestCase]
    public void TheBlocksOwnStreamsAreRead()
    {
        (byte[] data, MdlInfo info, MdlClothBlock block) = Model();
        AssertThat(Engine_MdlTransfer.TryRawCloth(data, info, block, out float[] weights, out float[] clusters)).IsTrue();
        AssertThat(clusters[4]).IsEqual(4f);
        AssertThat(weights[(2 * 4) + 3]).IsEqual(2.75f);
    }

    [TestCase]
    public void AnUnusableTransferIsRefused()
    {
        (byte[] data, MdlInfo info, MdlClothBlock block) = Model(lastCluster: 8f);
        AssertThat(Engine_MdlTransfer.TryRawCloth(data, info, block, out _, out _)).IsFalse();
        (data, info, block) = Model();
        AssertThat(Engine_MdlTransfer.TryRawCloth(data[..^1], info, block, out _, out _)).IsFalse();
        info.ShDescriptor = new uint[] { 2, 3, 2, 4, 0 };
        AssertThat(Engine_MdlTransfer.TryRawCloth(data, info, block, out _, out _)).IsFalse();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void TheClothsMeshCarriesItPerSurfaceAndKeepsThePosesLayout()
    {
        ClothPatch patch = ClothPatch.Capture(new[]
        {
            new ClothPiece { Asset = Triangle(false) }, new ClothPiece { Asset = Triangle(true) },
        })!;
        ArrayMesh mesh = patch.Built;
        Godot.Collections.Array tables = mesh.GetMeta(Engine_MdlTransfer.SurfaceTablesMeta).AsGodotArray();
        Godot.Collections.Array descriptors = mesh.GetMeta(Engine_MdlTransfer.SurfaceDescriptorsMeta).AsGodotArray();
        AssertThat(descriptors[0].AsInt32Array().Length).IsEqual(0);
        AssertThat(descriptors[1].AsInt32Array().Length).IsEqual(5);
        AssertThat(tables[1].AsFloat32Array().Length).IsEqual(120);

        Godot.Collections.Array arrays = mesh.SurfaceGetArrays(1);
        AssertThat(arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array()[1]).IsEqual(new Vector2(1f, 0f));
        AssertThat(arrays[(int)Mesh.ArrayType.Custom0].AsFloat32Array()[11]).IsEqual(2.75f);
        AssertThat(arrays[(int)Mesh.ArrayType.Custom3].AsFloat32Array()[4]).IsEqual(4f);

        // The pose is written into the vertex buffer by offset: the channels must not move it.
        foreach (Mesh.ArrayType part in new[] { Mesh.ArrayType.Vertex, Mesh.ArrayType.Normal, Mesh.ArrayType.Tangent })
        {
            AssertThat(OffsetOf(mesh, 1, part)).IsEqual(OffsetOf(mesh, 0, part));
        }
    }

    private static uint OffsetOf(ArrayMesh mesh, int surface, Mesh.ArrayType part) =>
        RenderingServer.MeshSurfaceGetFormatOffset(
            (RenderingServer.ArrayFormat)(long)mesh.SurfaceGetFormat(surface), Vertices, (int)part);

    [TestCase]
    [RequireGodotRuntime]
    public void AClothWithoutTransferKeepsThePlainMesh()
    {
        ArrayMesh mesh = ClothPatch.Capture(new[] { new ClothPiece { Asset = Triangle(false) } })!.Built;
        AssertThat(mesh.HasMeta(Engine_MdlTransfer.SurfaceDescriptorsMeta)).IsFalse();
        AssertThat((mesh.SurfaceGetFormat(0) & Mesh.ArrayFormat.FormatCustom0) == 0).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AClothIsLitByItsOwnersProbe()
    {
        var owner = new MeshInstance3D();
        var cloth = new Engine_ClothBody();
        var other = new MeshInstance3D();
        owner.AddChild(cloth);
        owner.AddChild(other);
        try
        {
            AssertThat(Engine_ClassicTransfer.ProbeOf(cloth, out _, out _, out _)).IsFalse();
            owner.SetMeta(Engine_LevelBakedLighting.ProbeMetaName,
                new Godot.Collections.Array<Vector4> { Vector4.One, Vector4.One * 2f, Vector4.One * 3f });
            AssertThat(Engine_ClassicTransfer.ProbeOf(cloth, out Vector4 r, out _, out Vector4 b)).IsTrue();
            AssertThat(r).IsEqual(Vector4.One);
            AssertThat(b).IsEqual(Vector4.One * 3f);
            AssertThat(Engine_ClassicTransfer.ProbeOf(other, out _, out _, out _)).IsFalse();
        }
        finally
        {
            owner.Free();
        }
    }

    /// <summary>A moving character's sample is kept beside its node, and the classic ambient reads it there.</summary>
    [TestCase]
    [RequireGodotRuntime]
    public void ACharacterIsLitByTheProbeItStandsAt()
    {
        var body = new MeshInstance3D();
        LightProbeField? before = Engine_LevelBakedLighting.CurrentProbes;
        try
        {
            AssertThat(Engine_ClassicTransfer.ProbeOf(body, out _, out _, out _)).IsFalse();
            var coefficients = new Vector3[2 * LightProbeField.ShCoefficients];
            Array.Fill(coefficients, new Vector3(1f, 2f, 3f));
            Engine_LevelBakedLighting.CurrentProbes = new LightProbeField
            {
                ProbePositions = new[] { Vector3.Zero, Vector3.One },
                ProbeCoefficients = coefficients,
                CellPlanes = new[] { new[] { new Vector4(1f, 0f, 0f, 10f) }, Array.Empty<Vector4>() },
                CellLinks = new[] { Array.Empty<int>(), Array.Empty<int>() },
                CellBoundsMin = Vector3.One * -10f,
                CellBoundsMax = Vector3.One * 10f,
            };
            Engine_LevelBakedLighting.LightEntityAt(body, Vector3.Zero, null);
            AssertThat(Engine_ClassicTransfer.ProbeOf(body, out Vector4 r, out _, out Vector4 b)).IsTrue();
            AssertThat(r.X > 0f && b.X > r.X).IsTrue();
        }
        finally
        {
            Engine_LevelBakedLighting.CurrentProbes = before;
            body.Free();
        }
    }
}
