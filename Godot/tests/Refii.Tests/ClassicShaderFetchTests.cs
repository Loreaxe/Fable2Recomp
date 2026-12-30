namespace Refii.Tests;

using System;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using Refii.Models;

/// <summary>
/// The texture helpers a translated Classic shader calls: Godot's compiler takes each of them, and
/// split screen's rewrite of a view's own textures finds each. The shader text is written here.
/// What the translator emits is tested where it is built (src/shader/tests).
/// </summary>
[TestSuite]
public class ClassicShaderFetchTests
{
    private const string Declarations =
        "shader_type spatial;\nrender_mode unshaded;\n" +
        "#include \"res://src/Engine/material/xenos_common.gdshaderinc\"\n" +
        "uniform sampler2D ps_a : hint_default_black;\n" +
        "uniform sampler2D ps_screen : hint_screen_texture, filter_linear, repeat_disable;\n" +
        "uniform sampler2D ps_depth : hint_depth_texture, filter_nearest, repeat_disable;\n" +
        "uniform sampler2DArray ps_layers : hint_default_black, filter_nearest;\n" +
        "uniform sampler3D ps_a_3d : hint_default_black;\n" +
        "uniform samplerCube ps_a_cube : hint_default_black;\n";

    private static bool Compiles(string body)
    {
        using var shader = new Shader
        {
            Code = Declarations + "void fragment() {\n\tvec4 r0 = vec4(UV, 0.0, 0.0);\n\tvec4 r1 = vec4(0.0);\n" +
                "\tCubeMapData cube;\n\tcube.index = 0;\n\tcube.dirs[0] = NORMAL;\n\tcube.dirs[1] = NORMAL;\n" +
                body + "\tALBEDO = r1.xyz;\n}\n",
        };
        // A shader Godot refused has no uniforms.
        return shader.GetShaderUniformList().Count != 0;
    }

    [TestCase]
    [RequireGodotRuntime]
    public void GodotCompilesEveryFetchOfAStatedLevel()
    {
        AssertThat(Compiles("\tr1 += xr_tfetch2D_no_such_helper(ps_a, r0.xy);\n")).IsFalse();
        foreach (string level in new[] { "0.0, 0", "r0.z, xr_level(textureQueryLevels(ps_a), r0.z)" })
        {
            AssertThat(Compiles(
                "\tr1 += xr_tfetch1D_offset_lod(ps_a, r0.x, 0.5, " + level + ");\n" +
                "\tr1 += xr_tfetch2D_lod(ps_a, r0.xy, vec2(0.5, 1.5), " + level + ");\n" +
                "\tr1 += xr_tfetch2D_denorm_lod(ps_a, r0.xy, vec2(0.5, 1.5), " + level + ");\n" +
                "\tr1 += xr_tfetch2D_mirror_lod(ps_a, r0.xy, vec2(0.5, 1.5), " + level + ");\n")).IsTrue();
        }
        AssertThat(Compiles("\tr1 += xr_tfetch2D_screen_lod(ps_screen, r0.xy, vec2(0.5, 1.5), 0.0, 0);\n")).IsTrue();
        AssertThat(Compiles("\tr1 += xr_tfetch2D_depth_lod(ps_depth, r0.xy, vec2(0.5, 1.5), 0.0, 0);\n")).IsTrue();
        AssertThat(Compiles("\tr1 += xr_tfetch2D_layer_lod(ps_layers, r0.xy, vec2(0.5, 1.5), 1.0, 0.0, 0);\n")).IsTrue();
        AssertThat(Compiles("\tr1 += xr_tfetch3D_lod(ps_a_3d, r0.xyz, 1.5);\n")).IsTrue();
        AssertThat(Compiles("\tr1 += xr_tfetchCube_lod(ps_a_cube, r0.xyz, cube, 1.5);\n")).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void GodotCompilesEveryFetchWithGradientsTakenAhead()
    {
        const string gradients = "\tvec2 xr_dx0 = dFdx(r0.xy), xr_dy0 = dFdy(r0.xy);\n\tif (r0.x > 0.5)\n\t{\n";
        AssertThat(Compiles(gradients +
            "\tr1 += xr_tfetch1D_offset_grad(ps_a, r0.x, 0.5, xr_dx0.x, xr_dy0.x);\n" +
            "\tr1 += xr_tfetch2D_grad(ps_a, r0.xy, vec2(0.5, 1.5), xr_dx0, xr_dy0);\n" +
            "\tr1 += xr_tfetch2D_grad(ps_a, r0.xy, vec2(0.5, 1.5), xr_dx0 * exp2(-0.5), xr_dy0 * exp2(-0.5));\n" +
            "\tr1 += xr_tfetch2D_denorm_grad(ps_a, r0.xy, vec2(0.5, 1.5), xr_dx0, xr_dy0);\n\t}\n")).IsTrue();
        AssertThat(Compiles(gradients +
            "\tr1 += xr_tfetch2D_depth_grad(ps_depth, r0.xy, vec2(0.5, 1.5), xr_dx0, xr_dy0);\n\t}\n")).IsTrue();
        AssertThat(Compiles("\tvec3 xr_dx0 = dFdx(r0.xyz), xr_dy0 = dFdy(r0.xyz);\n" +
            "\tr1 += xr_tfetch3D_grad(ps_a_3d, r0.xyz, xr_dx0, xr_dy0);\n" +
            "\tr1 += xr_tfetchCube_grad(ps_a_cube, r0.xyz, cube, xr_dx0, xr_dy0);\n")).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void GodotCompilesGradientsHandedToAnInstruction() =>
        AssertThat(Compiles("\tvec2 xr_dx0 = dFdx(r0.xy), xr_dy0 = dFdy(r0.xy);\n" +
            "\tr1.xyz = xr_getGradients(xr_dx0, xr_dy0).xzy;\n")).IsTrue();

    /// <summary>
    /// The far-tree cards read the haze tables in the vertex stage, which the title binds clamped:
    /// repeating, a card straight away from the sun took half its haze from the table's sunward end.
    /// </summary>
    [TestCase]
    [RequireGodotRuntime]
    public void TheFarTreeCardsReadTheHazeTablesClamped()
    {
        if (!Engine_ClassicShaders.Available)
        {
            GD.Print("[test] no translated shaders: the cards' haze samplers are not checked");
            return;
        }
        string code = Engine_ClassicShaders.Compose("VSHADER_TREEBILLBOARD", "PSHADER_TREEBILLBOARD", "unshaded", 0, string.Empty)!.Code;
        foreach (string sampler in new[] { "vs_s16", "vs_s17" })
        {
            AssertThat(code).Contains("uniform sampler2D " + sampler + " : hint_default_black, filter_linear, repeat_disable;");
        }
    }

    [TestCase]
    public void TheSecondViewsTwinTakesEveryFormOfFetch()
    {
        string pixel =
            "uniform sampler2D ps_a : hint_default_black;\nuniform sampler2D ps_ab : hint_default_black;\n" +
            "\tr0 = xr_tfetch2D(ps_a, r0.xy, vec2(0.5, 0.5)).xyzw;\n" +
            "\tr1 = xr_tfetch2D_lod(ps_a, r1.xy, vec2(0.5, 0.5), 1.0, xr_level(textureQueryLevels(ps_a), 1.0)).xyzw;\n" +
            "\tr3 = xr_tfetch2D_grad(ps_a, r3.xy, vec2(0.5, 0.5), xr_dx0, xr_dy0).xyzw;\n" +
            "\tr4 = xr_tfetch2D_mirror(ps_a, r4.xy, vec2(0.5, 0.5)).xyzw;\n" +
            "\tr5 = xr_tfetch2D_mirror_lod(ps_a, r5.xy, vec2(0.5, 0.5), 0.0, 0).xyzw;\n" +
            "\tr2 = xr_tfetch2D_lod(ps_ab, r1.xy, vec2(0.5, 0.5), 0.0, 0).xyzw;\n";

        Engine_ClassicShaders.RewriteViewSamplers(Engine_ClassicShaders.ViewSampler("ps_a"), ref pixel);

        AssertThat(pixel.Contains("uniform sampler2D xr_second_ps_a : hint_default_black;", StringComparison.Ordinal)).IsTrue();
        AssertThat(pixel.Contains("\tr0 = (XR_SECOND_VIEW ? xr_tfetch2D(xr_second_ps_a, r0.xy, vec2(0.5, 0.5)) : " +
            "xr_tfetch2D(ps_a, r0.xy, vec2(0.5, 0.5))).xyzw;\n", StringComparison.Ordinal)).IsTrue();
        AssertThat(pixel.Contains("\tr1 = (XR_SECOND_VIEW ? xr_tfetch2D_lod(xr_second_ps_a, r1.xy, vec2(0.5, 0.5), 1.0, " +
            "xr_level(textureQueryLevels(xr_second_ps_a), 1.0)) : xr_tfetch2D_lod(ps_a, r1.xy, vec2(0.5, 0.5), 1.0, " +
            "xr_level(textureQueryLevels(ps_a), 1.0))).xyzw;\n", StringComparison.Ordinal)).IsTrue();
        AssertThat(pixel.Contains("\tr3 = (XR_SECOND_VIEW ? xr_tfetch2D_grad(xr_second_ps_a, r3.xy, vec2(0.5, 0.5), xr_dx0, xr_dy0) : " +
            "xr_tfetch2D_grad(ps_a, r3.xy, vec2(0.5, 0.5), xr_dx0, xr_dy0)).xyzw;\n", StringComparison.Ordinal)).IsTrue();
        AssertThat(pixel.Contains("\tr4 = (XR_SECOND_VIEW ? xr_tfetch2D_mirror(xr_second_ps_a, r4.xy, vec2(0.5, 0.5)) : " +
            "xr_tfetch2D_mirror(ps_a, r4.xy, vec2(0.5, 0.5))).xyzw;\n", StringComparison.Ordinal)).IsTrue();
        AssertThat(pixel.Contains("\tr5 = (XR_SECOND_VIEW ? xr_tfetch2D_mirror_lod(xr_second_ps_a, r5.xy, vec2(0.5, 0.5), 0.0, 0) : " +
            "xr_tfetch2D_mirror_lod(ps_a, r5.xy, vec2(0.5, 0.5), 0.0, 0)).xyzw;\n", StringComparison.Ordinal)).IsTrue();
        AssertThat(pixel.Contains("\tr2 = xr_tfetch2D_lod(ps_ab, r1.xy, vec2(0.5, 0.5), 0.0, 0).xyzw;\n", StringComparison.Ordinal)).IsTrue();
    }
}
