namespace Refii.Titles.Fable3;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Refii.Core;
using Refii.Ui;

/// <summary>
/// WHAT OF THE MAP IS MADE READY BEFORE IT IS FIRST OPENED. The map's first frame used to build
/// everything at once: its models, and the shaders and pipelines of the lit materials they take on the
/// table, seconds of one or two frames behind the guest's black.
/// </summary>
/// <remarks>
/// THE SHADERS, behind the first loading screen: one bare material each (<see cref="Shaders"/>), because
/// the renderer waits for a new shader on the frame that takes it in. No model is read for it, so the
/// region's own load keeps the disk, the workers and the upload queue it waits on to itself.
///
/// THE PIPELINES, in play: one small triangle per surface kind (<see cref="Kinds"/>) stands on the table,
/// unseen, one after another, and the renderer compiles for it in the background.
///
/// THE MODELS the map opens on (<see cref="Ahead"/>), in play and only where memory is plentiful
/// (<see cref="PlanFor"/>): about 40 MB of the 100 all the map's models would take. Anywhere else, and for
/// a closer view, a model loads when the map asks for it.
/// </remarks>
public static class Fable3MapWarmup
{
	/// <summary>Where the map tables' models stand in the banks.</summary>
	public const string Models = @"art\gui\3dmap\";

	/// <summary>Seconds between two pipelines' triangles, and between two models.</summary>
	public const double Pace = 0.25;

	/// <summary>A surface as the renderer keys it: its material's shader and its vertex layout.</summary>
	public readonly record struct Kind(Engine_UiStageMaterial.Shading Shader, ulong Format);

	/// <summary>The two layouts, with the second texture coordinate or without, and the one with bones.</summary>
	private const ulong Full = 0x103F, OneUv = 0x101F, Boned = 0x1C1F;

	private static Engine_UiStageMaterial.Shading Solid(bool normal) => new(Engine_UiStageMaterial.Cover.Solid, normal, false);

	private static Engine_UiStageMaterial.Shading Cutout(bool normal) => new(Engine_UiStageMaterial.Cover.Cutout, normal, false);

	private static Engine_UiStageMaterial.Shading Translucent(bool normal) => new(Engine_UiStageMaterial.Cover.Translucent, normal, false);

	/// <summary>
	/// Every surface kind of the map's 261 shipped models, the lands' and icons' first. All their surfaces
	/// are triangles. A mod's model of another kind waits for its pipelines when it is shown.
	/// </summary>
	public static readonly IReadOnlyList<Kind> Kinds = new Kind[]
	{
		new(Solid(false), Full), new(Translucent(false), Full), new(Cutout(false), Full),
		new(Translucent(false), Boned), new(Solid(false), Boned), new(Cutout(false), Boned),
		new(Cutout(true), Boned), new(Translucent(true), Boned), new(Solid(true), Boned),
		new(Translucent(false), OneUv), new(Solid(true), Full), new(Solid(false), OneUv), new(Translucent(true), OneUv),
	};

	/// <summary>The shaders those kinds take.</summary>
	public static IReadOnlyList<Engine_UiStageMaterial.Shading> Shaders { get; } =
		Kinds.Select(kind => kind.Shader).Distinct().ToArray();

	public enum Plan
	{
		/// <summary>Nothing: the map builds what it shows as it is opened.</summary>
		Off,

		/// <summary>The shaders and pipelines, which keep no model or texture.</summary>
		Pipelines,

		/// <summary>And the models the map opens on, kept.</summary>
		PipelinesAndModels,
	}

	/// <summary>
	/// How much this machine prepares. Models are only kept with <see cref="MemoryTier.High"/> memory and a
	/// graphics card with memory of its own: a phone or a Steam Deck shares one memory for both.
	/// </summary>
	public static Plan PlanFor(bool enabled, MemoryTier tier, bool mobile, bool sharedMemory) =>
		!enabled ? Plan.Off
		: tier == MemoryTier.High && !mobile && !sharedMemory ? Plan.PipelinesAndModels
		: Plan.Pipelines;

	/// <summary>Whether the next piece of in-play work may start: never behind a loading screen or with a map up.</summary>
	public static bool Due(bool covered, bool world, bool mapUp, double sinceLast) =>
		!covered && world && !mapUp && sinceLast >= Pace;

	/// <summary>The models the map opens on, in the order they load: the lands, then the icons on them.</summary>
	public static List<string> Ahead(IEnumerable<string> paths) =>
		paths.Distinct(StringComparer.OrdinalIgnoreCase).Where(path => Rank(path) < 2)
			.OrderBy(Rank).ThenBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();

	private static int Rank(string path)
	{
		string leaf = path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
		return leaf.StartsWith("map3d", StringComparison.OrdinalIgnoreCase) ||
			leaf.Contains("_ground", StringComparison.OrdinalIgnoreCase) ? 0
			: leaf.StartsWith("gi_icon_", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
	}

	/// <summary>One small triangle in the vertex layout <paramref name="format"/>.</summary>
	public static ArrayMesh Triangle(ulong format)
	{
		var arrays = new Godot.Collections.Array();
		arrays.Resize((int)Mesh.ArrayType.Max);
		void Put(Mesh.ArrayType type, Mesh.ArrayFormat bit, Variant value)
		{
			if ((format & (ulong)bit) != 0)
			{
				arrays[(int)type] = value;
			}
		}

		Put(Mesh.ArrayType.Vertex, Mesh.ArrayFormat.FormatVertex, new Vector3[] { new(0f, 0f, 0f), new(0.01f, 0f, 0f), new(0f, 0.01f, 0f) });
		Put(Mesh.ArrayType.Normal, Mesh.ArrayFormat.FormatNormal, new Vector3[] { new(0f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, 1f) });
		Put(Mesh.ArrayType.Tangent, Mesh.ArrayFormat.FormatTangent, new float[] { 1f, 0f, 0f, 1f, 1f, 0f, 0f, 1f, 1f, 0f, 0f, 1f });
		Put(Mesh.ArrayType.Color, Mesh.ArrayFormat.FormatColor, new Color[] { Colors.White, Colors.White, Colors.White });
		Put(Mesh.ArrayType.TexUV, Mesh.ArrayFormat.FormatTexUV, new Vector2[3]);
		Put(Mesh.ArrayType.TexUV2, Mesh.ArrayFormat.FormatTexUV2, new Vector2[3]);
		Put(Mesh.ArrayType.Bones, Mesh.ArrayFormat.FormatBones, new int[12]);
		Put(Mesh.ArrayType.Weights, Mesh.ArrayFormat.FormatWeights, new float[] { 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f });
		Put(Mesh.ArrayType.Index, Mesh.ArrayFormat.FormatIndex, new int[] { 0, 1, 2 });
		var mesh = new ArrayMesh();
		Engine_ArrayMeshes.AddSurface(mesh, Mesh.PrimitiveType.Triangles, arrays);
		return mesh;
	}
}
