namespace Refii.Tests.Material;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GdUnit4;
using Refii.Bnk;
using Refii.Core;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>Fable 3's vertex occlusion for its translated stages (Engine_ClassicOcclusionFable3).</summary>
[TestSuite]
public class ClassicOcclusionFable3Tests
{
    private const string Transfer = "r2.xyzw = vec4(xr_file_pos(VERTEX), CUSTOM3.x).xyzw;";
    private const string Repeated = "r0.xyzw = vec4(xr_file_pos(VERTEX), UV.x).zxwy;";
    private const string Plain = "r1.xyzw = vec4(xr_file_pos(VERTEX), 1.0).xyzw;";
    private const string Occluded = "vec4(xr_file_pos(VERTEX), 1.0 - CUSTOM3.x)";

    private static void As(Engine_Title title, Action body)
    {
        Engine_Title previous = Engine_Title.Active;
        Engine_Title.Active = title;
        try
        {
            body();
        }
        finally
        {
            Engine_Title.Active = previous;
        }
    }

    [TestCase]
    public void EveryFamilyReadsTheShadeAndNothingElseChanges() => As(Engine_Title.Fable3, () =>
    {
        foreach ((string entry, string line) in new[]
        {
            ("VSHADER_STANDARDMATERIAL_AMB2_COL0_SKN0_FIX0_SP0", Transfer),
            ("VSHADER_STANDARDMATERIAL_AMB0_COL0_SKN0_FIX0_SP0", Plain),
            ("VSHADER_TREEMATERIAL_LGHTS1_AMB2_SP0_TRUNK0", Transfer),
            ("VSHADER_REPEATEDMATERIAL_COLL0_GRASS0_NRM0_WIND0", Repeated),
            ("VSHADER_OVERLAYCLUSTERMATERIAL_AMB2_SKN0_FIX0_SP0", Transfer),
        })
        {
            string adapted = Engine_ClassicOcclusionFable3.AdaptStage(entry, "a;\n" + line + "\nUV.x; CUSTOM3.yzw;");
            AssertThat(adapted).Contains(Occluded);
            AssertThat(adapted.EndsWith("\nUV.x; CUSTOM3.yzw;", StringComparison.Ordinal)).IsTrue();
        }
        foreach (string other in new[] { "VSHADER_LANDSCAPEMATERIAL_AMB0_CLF0", "VSHADER_TREEBILLBOARD", "VSHADER_OCEAN_WATER" })
        {
            AssertThat(Engine_ClassicOcclusionFable3.AdaptStage(other, Plain)).IsEqual(Plain);
        }
    });

    [TestCase]
    public void Fable2KeepsItsClustersInTheLane() => As(Engine_Title.Fable2, () =>
        AssertThat(Engine_ClassicOcclusionFable3.AdaptStage("VSHADER_STANDARDMATERIAL_AMB2", Transfer)).IsEqual(Transfer));

    [TestCase]
    public void TheShadeIsWhatThePositionsWLeaves()
    {
        // Two rigid parts of two and one vertices; halves 1, 0.5, 0.
        var body = new byte[60];
        ushort[] w = { 0x3C00, 0x3800, 0x0000 };
        for (int v = 0; v < 3; v++)
        {
            body[(v * 20) + 6] = (byte)(w[v] >> 8);
            body[(v * 20) + 7] = (byte)w[v];
        }
        var info = new MdlInfo { Body = body };
        info.MeshBuffers.Add(new MdlMeshBuffer { IsEngineRigid = true, VertexCount = 2, VertexOffset = 0 });
        info.MeshBuffers.Add(new MdlMeshBuffer { IsEngineRigid = true, VertexCount = 1, VertexOffset = 40 });
        AssertThat(Engine_ClassicOcclusionFable3.TryShade(Array.Empty<byte>(), info, new[] { 2, 0, 1 }, out float[] shade)).IsTrue();
        AssertThat(shade.Length).IsEqual(12);
        AssertThat(shade[0]).IsEqual(1f);
        AssertThat(shade[4]).IsEqual(0f);
        AssertThat(shade[8]).IsEqual(0.5f);
        AssertThat(Engine_ClassicOcclusionFable3.TryShade(Array.Empty<byte>(), info, new[] { 3 }, out _)).IsFalse();
    }

    /// <summary>The player's own files: every part states an occlusion, models and cloth alike. Skipped without them.</summary>
    [TestCase]
    public void ShippedModelsStateAnOcclusionInEveryLayout()
    {
        if (ShippedGameFiles.GameFolder("Fable3") is not { } game)
        {
            return;
        }
        As(Engine_Title.Fable3, () =>
        {
            using BnkFileSystem fs = BnkFileSystem.Mount(game);
            string[] models = fs.EnumerateAllFiles().Select(f => f.VirtualPath)
                .Where(p => p.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)).Distinct().OrderBy(p => p, StringComparer.Ordinal).ToArray();
            int rigid = 0, skinned = 0, cloth = 0;
            var wrong = new List<string>();
            foreach (string path in models)
            {
                if (rigid >= 200 && skinned >= 200 && cloth >= 20)
                {
                    break;
                }
                if (!fs.TryGetFile(path, out BnkFile file) || !Engine_MdlData.TryParseInfo(file.ReadAllBytes(), out MdlInfo info, out _) ||
                    info.IsStub || info.Body is not { } body)
                {
                    continue;
                }
                int first = 0;
                foreach (MdlMeshBuffer part in info.MeshBuffers)
                {
                    int count = (int)part.VertexCount;
                    if (count > 0 && !part.SharesLod0Vertices && (part.IsEngineRigid || part.IsEngineSkinned))
                    {
                        if (!Engine_ClassicOcclusionFable3.TryShade(body, info, Enumerable.Range(first, count).ToArray(), out float[] shade) ||
                            shade.Where((_, i) => i % 4 == 0).Average() > 0.9f)
                        {
                            wrong.Add(path);
                        }
                        _ = part.IsEngineSkinned ? skinned++ : rigid++;
                    }
                    first += count;
                }
                foreach (MdlClothBlock block in info.ClothBlocks)
                {
                    float[] shade = Engine_ClassicOcclusionFable3.ShadeOfCloth(body, block);
                    if (shade.Length != (int)block.SimVertexCount * 4 || shade.Where((_, i) => i % 4 == 0).Average() > 0.9f)
                    {
                        wrong.Add(path + " cloth");
                    }
                    cloth++;
                }
            }
            AssertThat(rigid > 0 && skinned > 0 && cloth > 0).OverrideFailureMessage($"{rigid} rigid, {skinned} skinned, {cloth} cloth").IsTrue();
            AssertThat(wrong.Count * 50 < rigid + skinned + cloth)
                .OverrideFailureMessage($"{wrong.Count} of {rigid}+{skinned}+{cloth}: {string.Join(", ", wrong.Take(8))}").IsTrue();
        });
    }
}
