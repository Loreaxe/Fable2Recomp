namespace Refii.Tests.Titles;

using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Refii.Titles.Fable3;
using static GdUnit4.Assertions;
using Cover = Refii.Ui.Engine_UiStageMaterial.Cover;
using Kind = Refii.Titles.Fable3.Fable3MapWarmup.Kind;
using Shading = Refii.Ui.Engine_UiStageMaterial.Shading;
using Step = Refii.Titles.Fable3.Fable3MapWarmup.Step;

/// <summary>What of the world map is made ready before its first open (Fable3MapWarmup). Pure.</summary>
[TestSuite]
public class Fable3MapWarmupTests
{
	private static readonly Shading Plain = new(Cover.Solid, true, false);
	private static readonly Shading Glass = new(Cover.Translucent, true, false);

	[TestCase]
	public void TheLandsLoadFirstThenTheIcons()
	{
		List<string> order = Fable3MapWarmup.Order(new[]
		{
			@"art\gui\3dmap\dotxsi\gui_ben\gui_ben.mdl",
			@"art\gui\3dmap\dotxsi\gi_icon_canyon\gi_icon_canyon.mdl",
			@"art\gui\3dmap\dotxsi\gi_castle_ground\gi_castle_ground.mdl",
			"art/gui/3dmap/dotxsi/map3d/map3d.mdl",
			@"ART\gui\3dmap\dotxsi\gui_ben\gui_ben.mdl",
		});
		AssertThat(order.Select(path => path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..]).ToArray())
			.ContainsExactly("map3d.mdl", "gi_castle_ground.mdl", "gi_icon_canyon.mdl", "gui_ben.mdl");
	}

	/// <summary>A new shader makes the frame wait, so it is taken in only behind a loading screen.</summary>
	[TestCase]
	public void ANewShaderWaitsForALoadingScreen()
	{
		var kinds = new HashSet<Kind>();
		var shaders = new HashSet<Shading>();
		var model = new[] { new Kind(Plain, 7, 3) };
		AssertThat(Fable3MapWarmup.Admit(model, kinds, shaders, false)).IsEqual(Step.Wait);
		AssertThat(Fable3MapWarmup.Admit(model, kinds, shaders, true)).IsEqual(Step.Place);
	}

	[TestCase]
	public void ANewVertexLayoutOfAKnownShaderIsPlacedInPlay()
	{
		var kinds = new HashSet<Kind> { new(Plain, 7, 3) };
		var shaders = new HashSet<Shading> { Plain };
		AssertThat(Fable3MapWarmup.Admit(new[] { new Kind(Plain, 7, 3) }, kinds, shaders, false)).IsEqual(Step.Nothing);
		AssertThat(Fable3MapWarmup.Admit(new[] { new Kind(Plain, 9, 3) }, kinds, shaders, false)).IsEqual(Step.Place);
		// One surface of a new shader makes the whole model wait.
		var mixed = new[] { new Kind(Plain, 9, 3), new Kind(Glass, 7, 3) };
		AssertThat(Fable3MapWarmup.Admit(mixed, kinds, shaders, false)).IsEqual(Step.Wait);
		AssertThat(Fable3MapWarmup.Admit(mixed, kinds, shaders, true)).IsEqual(Step.Place);
	}
}
