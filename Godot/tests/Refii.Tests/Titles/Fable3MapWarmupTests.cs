namespace Refii.Tests.Titles;

using System.Linq;
using GdUnit4;
using Godot;
using Refii.Core;
using Refii.Titles.Fable3;
using Refii.Ui;
using static GdUnit4.Assertions;
using Plan = Refii.Titles.Fable3.Fable3MapWarmup.Plan;

/// <summary>What of the world map is made ready before its first open, and on which machines (Fable3MapWarmup).</summary>
[TestSuite]
public class Fable3MapWarmupTests
{
	[TestCase]
	public void OnlyTheLandsAndTheirIconsLoadAhead()
	{
		string[] ahead = Fable3MapWarmup.Ahead(new[]
		{
			@"art\gui\3dmap\dotxsi\gui_ben\gui_ben.mdl",
			@"art\gui\3dmap\dotxsi\gi_icon_canyon\gi_icon_canyon.mdl",
			@"art\gui\3dmap\dotxsi\gi_castle_ground\gi_castle_ground.mdl",
			"art/gui/3dmap/dotxsi/map3d/map3d.mdl",
			"ART/gui/3dmap/dotxsi/map3d/map3d.mdl",
		}).Select(path => path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..]).ToArray();
		AssertThat(string.Join(" ", ahead)).IsEqual("map3d.mdl gi_castle_ground.mdl gi_icon_canyon.mdl");
	}

	/// <summary>Models are kept only where memory is plentiful and the graphics card has its own.</summary>
	[TestCase]
	public void ModelsAreKeptOnlyWithMemoryToSpare()
	{
		AssertThat(Fable3MapWarmup.PlanFor(true, MemoryTier.High, false, false)).IsEqual(Plan.PipelinesAndModels);
		// A Steam Deck: 16 GB, shared with its graphics.
		AssertThat(Fable3MapWarmup.PlanFor(true, MemoryTier.High, false, true)).IsEqual(Plan.Pipelines);
		// Phones, whatever their memory.
		AssertThat(Fable3MapWarmup.PlanFor(true, MemoryTier.High, true, false)).IsEqual(Plan.Pipelines);
		AssertThat(Fable3MapWarmup.PlanFor(true, MemoryTier.Medium, false, false)).IsEqual(Plan.Pipelines);
		AssertThat(Fable3MapWarmup.PlanFor(true, MemoryTier.Low, false, false)).IsEqual(Plan.Pipelines);
		AssertThat(Fable3MapWarmup.PlanFor(false, MemoryTier.High, false, false)).IsEqual(Plan.Off);
	}

	/// <summary>A region's load keeps the workers and the upload queue to itself, and so does an open map.</summary>
	[TestCase]
	public void NothingIsPreparedBehindALoadingScreenOrAnOpenMap()
	{
		AssertThat(Fable3MapWarmup.Due(false, true, false, Fable3MapWarmup.Pace)).IsTrue();
		AssertThat(Fable3MapWarmup.Due(false, true, false, Fable3MapWarmup.Pace / 2)).IsFalse();
		AssertThat(Fable3MapWarmup.Due(true, true, false, 10.0)).IsFalse();
		AssertThat(Fable3MapWarmup.Due(false, false, false, 10.0)).IsFalse();
		AssertThat(Fable3MapWarmup.Due(false, true, true, 10.0)).IsFalse();
	}

	[TestCase]
	public void EachKindIsListedOnce()
	{
		AssertThat(Fable3MapWarmup.Kinds.Distinct().Count()).IsEqual(Fable3MapWarmup.Kinds.Count);
		AssertThat(Fable3MapWarmup.Shaders.Count).IsEqual(6);
	}

	/// <summary>The triangle has the layout the shipped surface has: the pipelines are keyed by it.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void ATriangleHasTheLayoutItStandsFor()
	{
		foreach (Fable3MapWarmup.Kind kind in Fable3MapWarmup.Kinds)
		{
			using ArrayMesh mesh = Fable3MapWarmup.Triangle(kind.Format);
			AssertThat(mesh.GetSurfaceCount()).IsEqual(1);
			AssertThat((ulong)mesh.SurfaceGetFormat(0)).IsEqual(kind.Format);
		}
	}

	/// <summary>A dressed surface keeps every setting that decides the shader as the bare material has it.</summary>
	[TestCase]
	[RequireGodotRuntime]
	public void ADressedSurfaceTakesTheBareMaterialsShader()
	{
		var shader = new Shader { Code = "shader_type spatial; uniform sampler2D albedo_tex; uniform sampler2D normal_tex; uniform bool alpha_scissor_on; uniform bool has_normal;" };
		ImageTexture white = ImageTexture.CreateFromImage(Image.CreateEmpty(4, 4, false, Image.Format.Rgba8));
		foreach (Engine_UiStageMaterial.Shading shading in Fable3MapWarmup.Shaders)
		{
			var stated = new ShaderMaterial { Shader = shader };
			stated.SetShaderParameter("albedo_tex", white);
			if (shading.Normal)
			{
				stated.SetShaderParameter("normal_tex", white);
				stated.SetShaderParameter("has_normal", true);
			}
			if (shading.Cover == Engine_UiStageMaterial.Cover.Cutout)
			{
				stated.SetShaderParameter("alpha_scissor_on", true);
			}
			if (shading.Cover == Engine_UiStageMaterial.Cover.Translucent)
			{
				stated.NextPass = new ShaderMaterial { Shader = shader };
			}
			ArrayMesh mesh = Fable3MapWarmup.Triangle(0x103F);
			mesh.SurfaceSetMaterial(0, stated);
			AssertThat(Engine_UiStageMaterial.ShadingOf(mesh, 0)).IsEqual(shading);

			var node = new MeshInstance3D { Mesh = mesh };
			Engine_UiStageMaterial.Dress(node, mesh);
			var dressed = (StandardMaterial3D)node.GetSurfaceOverrideMaterial(0);
			StandardMaterial3D bare = Engine_UiStageMaterial.Bare(shading);
			AssertThat(dressed.Transparency).IsEqual(bare.Transparency);
			AssertThat(dressed.DepthDrawMode).IsEqual(bare.DepthDrawMode);
			AssertThat(dressed.CullMode).IsEqual(bare.CullMode);
			AssertThat(dressed.NormalEnabled).IsEqual(bare.NormalEnabled);
			AssertThat(dressed.EmissionEnabled).IsEqual(bare.EmissionEnabled);
			AssertThat(dressed.NormalEnabled).IsEqual(shading.Normal);
			AssertThat(dressed.AlbedoTexture).IsNotNull();
			node.Free();
		}
	}
}
