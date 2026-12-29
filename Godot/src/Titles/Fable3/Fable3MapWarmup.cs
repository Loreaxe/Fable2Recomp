namespace Refii.Titles.Fable3;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// WHAT OF THE MAP IS MADE READY BEFORE IT IS FIRST OPENED. The map's first frame used to build
/// everything at once: its models, and the shaders and pipelines of the lit materials they take on the
/// table, seconds of one or two frames behind the guest's black.
/// </summary>
/// <remarks>
/// The models load one after another off the main thread. A model that brings a surface kind no model
/// before it had (its material's shader and its vertex format) stands on the table, unseen, and its
/// pipelines compile in the background. The first piece of a shader is another matter: the renderer
/// waits for a new shader's compile on the frame that takes it in, so such a piece is placed only while
/// a loading screen covers the game (<see cref="Admit"/>), and waits for the next one otherwise.
/// Pure; <see cref="Fable3MapTable"/> does the work.
/// </remarks>
public static class Fable3MapWarmup
{
	/// <summary>Where the map tables' models stand in the banks.</summary>
	public const string Models = @"art\gui\3dmap\";

	/// <summary>A surface as the renderer keys it: its material's shader, then its vertex layout.</summary>
	public readonly record struct Kind(Refii.Ui.Engine_UiStageMaterial.Shading Shader, ulong Format, int Primitive);

	public enum Step
	{
		/// <summary>Every surface kind it has is ready already.</summary>
		Nothing,

		/// <summary>Stand it on the table now.</summary>
		Place,

		/// <summary>It brings a shader, and no loading screen covers the wait.</summary>
		Wait,
	}

	/// <summary>
	/// The models in the order they load: the lands, which the map opens on, then its icons, then the
	/// buildings and people a closer view shows.
	/// </summary>
	public static List<string> Order(IEnumerable<string> paths) =>
		paths.Distinct(StringComparer.OrdinalIgnoreCase)
			.OrderBy(Rank).ThenBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();

	private static int Rank(string path)
	{
		string leaf = path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
		return leaf.StartsWith("map3d", StringComparison.OrdinalIgnoreCase) ||
			leaf.Contains("_ground", StringComparison.OrdinalIgnoreCase) ? 0
			: leaf.StartsWith("gi_icon_", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
	}

	/// <summary>What to do with a loaded model of these surface kinds.</summary>
	public static Step Admit(
		IReadOnlyList<Kind> surfaces, IReadOnlySet<Kind> kinds,
		IReadOnlySet<Refii.Ui.Engine_UiStageMaterial.Shading> shaders, bool covered)
	{
		bool brings = false;
		foreach (Kind surface in surfaces)
		{
			if (kinds.Contains(surface))
			{
				continue;
			}

			if (!covered && !shaders.Contains(surface.Shader))
			{
				return Step.Wait;
			}

			brings = true;
		}

		return brings ? Step.Place : Step.Nothing;
	}
}
