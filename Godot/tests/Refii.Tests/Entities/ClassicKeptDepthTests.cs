using System;
using System.IO;
using GdUnit4;
using Godot;
using Refii.Entities;
using static GdUnit4.Assertions;

namespace Refii.Tests.Entities;

/// <summary>
/// A faded Classic body is tested against the depth it keeps, so both are placed by the same
/// arithmetic; Godot's own transform rounds differently and left holes in the body.
/// </summary>
[TestSuite]
public sealed class ClassicKeptDepthTests
{
    private const string Folder = "res://src/Engine/entities/";
    private const int Mask = 1;

    [TestCase]
    public void OnlyTheClassicRendererTakesTheClassicDepth()
    {
        int modern = Engine_EntityAppearance.KeptDepthFor(classic: false);
        int classic = Engine_EntityAppearance.KeptDepthFor(classic: true);

        AssertThat(Engine_EntityAppearance.OverlayShaderPath(modern)).IsEqual(Folder + "entity_fade_depth.gdshader");
        AssertThat(Engine_EntityAppearance.OverlayShaderPath(modern | Mask))
            .IsEqual(Folder + "entity_fade_depth_mask.gdshader");
        AssertThat(Engine_EntityAppearance.OverlayShaderPath(classic))
            .IsEqual(Folder + "classic_entity_fade_depth.gdshader");
        AssertThat(Engine_EntityAppearance.OverlayShaderPath(classic | Mask))
            .IsEqual(Folder + "classic_entity_fade_depth_mask.gdshader");
        AssertThat(Engine_EntityAppearance.OverlayShaderPath(Mask)).IsEqual(Folder + "entity_saturation_mask.gdshader");
    }

    /// <summary>The object matrix and the clip flip are the translator's own lines, and the dots read its lane order.</summary>
    [TestCase]
    public void TheDepthIsPlacedAsTheTranslatorPlacesTheBody()
    {
        string translator = Read("src/shader/thirdparty/XenosRecomp/XenosRecomp/shader_recompiler.cpp");
        string depth = Read("Godot/src/Engine/entities/classic_kept_depth_vertex.gdshaderinc");
        const string matrix = "mat4 xr_wvp = XR_D3D_CLIP * PROJECTION_MATRIX * MODELVIEW_MATRIX * XR_FILE_TO_MODEL;";

        AssertThat(translator).Contains(matrix);
        AssertThat(translator).Contains("POSITION = XR_D3D_CLIP * XR_POSITION_OUT(oPos);");
        AssertThat(depth).Contains(matrix);
        AssertThat(depth).Contains("POSITION = XR_D3D_CLIP * oPos;");
        for (int row = 0; row < 4; ++row)
        {
            AssertThat(depth).Contains($"oPos.{"xyzw"[row]} = dot(xr_row(xr_wvp, {row}).zxyw, xr_pos.zxyw);");
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void GodotTakesBothClassicDepths()
    {
        foreach (string name in new[] { "classic_entity_fade_depth", "classic_entity_fade_depth_mask" })
        {
            string code = GD.Load<Shader>(Folder + name + ".gdshader").Code;
            AssertThat(code).Contains("cull_back");
            // A shader Godot refused has no uniforms, so one is added to count.
            AssertThat(Uniforms(code)).IsEqual(1);
            AssertThat(Uniforms(code.Replace("ALBEDO", "NO_SUCH_NAME", StringComparison.Ordinal))).IsEqual(0);
        }
    }

    private static int Uniforms(string code)
    {
        using var shader = new Shader
        {
            Code = code.Replace("void fragment()", "uniform float probe;\nvoid fragment()", StringComparison.Ordinal),
        };
        return shader.GetShaderUniformList().Count;
    }

    private static string Read(string relative)
    {
        for (string? dir = AppContext.BaseDirectory; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            string file = Path.Combine(dir, relative);
            if (File.Exists(file))
            {
                return File.ReadAllText(file);
            }
        }

        throw new FileNotFoundException(relative);
    }
}
