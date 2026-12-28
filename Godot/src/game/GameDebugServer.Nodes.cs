using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;
using Godot;
using Refii.Core;
using Refii.Entities;
using Refii.Level;
using Refii.Lighting;
using Refii.Models;

namespace Refii.Game;

/// <summary>
/// The `node` op: what the drawn nodes at a place are, what they draw with and what lights them.
/// Reads only; each request walks the scene once.
/// </summary>
/// <remarks>
/// <c>{"op":"node","name":"bunting","near":"hero","count":4}</c>. <c>name</c> is part of the node's
/// name, its parent's name or its model path; <c>near</c> is "camera" (default), "hero" or
/// [x, y, z] in Godot's axes, the game's own with <c>"guest":true</c>; <c>radius</c> in metres and
/// <c>count</c> bound the answer, nearest box first. <c>"drawn":true</c> keeps what the main camera
/// can draw, <c>"screen":[x0,y0,x1,y1]</c> (0..1, from the top left) what reaches that part of the
/// picture; <c>"brief":true</c> gives one line each.
/// </remarks>
public partial class GameDebugServer
{
	private readonly record struct Found(GeometryInstance3D Node, Mesh? Mesh, string Model, Aabb Bounds, float Distance);

	internal static Dictionary<string, object?> DescribeNodes(JsonElement request, Node root, Viewport? viewport)
	{
		string name = request.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : string.Empty;
		int count = request.TryGetProperty("count", out JsonElement c) && c.TryGetInt32(out int wanted) ? Math.Clamp(wanted, 1, 200) : 4;
		float radius = request.TryGetProperty("radius", out JsonElement r) && r.TryGetSingle(out float metres) ? metres : float.PositiveInfinity;
		bool Flag(string key) => request.TryGetProperty(key, out JsonElement v) && v.ValueKind == JsonValueKind.True;
		bool brief = Flag("brief"), drawnOnly = Flag("drawn");
		Rect2? part = Numbers(request, "screen", 4) is { } s ? new Rect2(s[0], s[1], s[2] - s[0], s[3] - s[1]) : null;

		Camera3D? camera = viewport?.GetCamera3D();
		Vector3 point = camera?.GlobalPosition ?? Vector3.Zero;
		if (Numbers(request, "near", 3) is { } at)
		{
			point = new Vector3(at[0], at[1], at[2]);
			point = Flag("guest") ? Engine_GuestCoords.GuestToGodot(point) : point;
		}
		else if (request.TryGetProperty("near", out JsonElement near) && near.ValueKind == JsonValueKind.String && near.GetString() == "hero")
		{
			if (GameEntities.HeroPosition is not { } hero)
			{
				return new Dictionary<string, object?> { ["error"] = "no hero" };
			}
			point = hero;
		}

		var found = new List<Found>();
		Collect(root, name, point, radius, found);
		int matched = found.Count;
		found.Sort((a, b) => a.Distance.CompareTo(b.Distance));
		var nodes = new List<object?>();
		foreach (Found one in found)
		{
			if (nodes.Count >= count)
			{
				break;
			}
			string? hidden = NotDrawn(one, camera);
			Rect2? screen = OnScreen(one.Bounds, camera);
			// A box reaching behind the eye has no rectangle: it may cover any part.
			if ((drawnOnly && hidden is not null) || (part is { } wantedPart && screen is { } covered && !covered.Intersects(wantedPart)))
			{
				continue;
			}
			nodes.Add(brief ? Brief(one, hidden, screen) : Full(one, hidden, screen, camera, point));
		}
		return new Dictionary<string, object?>
		{
			["classic"] = Engine_ClassicMaterial.Active,
			["point"] = V(point),
			["matched"] = matched,
			["nodes"] = nodes,
		};
	}

	private static void Collect(Node node, string name, Vector3 point, float radius, List<Found> found)
	{
		if (node is GeometryInstance3D geometry && geometry.IsInsideTree())
		{
			Mesh? mesh = geometry switch
			{
				MeshInstance3D single => single.Mesh,
				MultiMeshInstance3D batch => batch.Multimesh?.Mesh,
				_ => null,
			};
			string model = ModelOf(geometry, mesh);
			if (name.Length == 0 || Has(geometry.Name, name) || Has(model, name) || Has(geometry.GetParent()?.Name, name))
			{
				Aabb bounds = geometry.GlobalTransform * geometry.GetAabb();
				float distance = point.Clamp(bounds.Position, bounds.End).DistanceTo(point);
				if (distance <= radius)
				{
					found.Add(new Found(geometry, mesh, model, bounds, distance));
				}
			}
		}
		foreach (Node child in node.GetChildren())
		{
			Collect(child, name, point, radius, found);
		}
	}

	private static bool Has(string? text, string part) => text?.Contains(part, StringComparison.OrdinalIgnoreCase) == true;

	/// <summary>The model a node draws: its own, else (a cloth, a split surface) the node's it hangs from.</summary>
	private static string ModelOf(Node node, Mesh? mesh)
	{
		if (node.HasMeta(Engine_PropStreamer.ModelPathMeta))
		{
			return node.GetMeta(Engine_PropStreamer.ModelPathMeta).AsString();
		}
		if (node.GetParent() is GeometryInstance3D parent && parent.HasMeta(Engine_PropStreamer.ModelPathMeta))
		{
			return parent.GetMeta(Engine_PropStreamer.ModelPathMeta).AsString();
		}
		return mesh is null ? string.Empty : mesh.ResourcePath.Length != 0 ? mesh.ResourcePath : mesh.ResourceName;
	}

	/// <summary>Why the main camera does not draw a node, or null when it does (occlusion apart).</summary>
	private static string? NotDrawn(Found one, Camera3D? camera)
	{
		GeometryInstance3D node = one.Node;
		if (!node.IsVisibleInTree())
		{
			return node.Visible ? "parent hidden" : "hidden";
		}
		if (node.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly)
		{
			return "casts only";
		}
		if (camera is null)
		{
			return "no camera";
		}
		if ((node.Layers & camera.CullMask) == 0)
		{
			return "layer off";
		}
		float distance = RangeDistance(one, camera);
		if (node.VisibilityRangeEnd > 0f && distance > node.VisibilityRangeEnd + node.VisibilityRangeEndMargin)
		{
			return "past its range";
		}
		if (node.VisibilityRangeBegin > 0f && distance < node.VisibilityRangeBegin - node.VisibilityRangeBeginMargin)
		{
			return "before its range";
		}
		foreach (Plane plane in camera.GetFrustum())
		{
			bool outside = true;
			for (int i = 0; i < 8 && outside; i++)
			{
				outside = plane.IsPointOver(one.Bounds.GetEndpoint(i));
			}
			if (outside)
			{
				return "out of view";
			}
		}
		return null;
	}

	private static float RangeDistance(Found one, Camera3D camera) => one.Bounds.GetCenter().DistanceTo(camera.GlobalPosition);

	/// <summary>The box on the picture (0..1), or null when a corner is behind the eye.</summary>
	private static Rect2? OnScreen(Aabb bounds, Camera3D? camera)
	{
		if (camera is null)
		{
			return null;
		}
		Vector2 size = camera.GetViewport().GetVisibleRect().Size;
		Rect2? covered = null;
		for (int i = 0; i < 8; i++)
		{
			Vector3 corner = bounds.GetEndpoint(i);
			if (camera.IsPositionBehind(corner))
			{
				return null;
			}
			Vector2 at = camera.UnprojectPosition(corner) / size;
			covered = covered is { } so ? so.Expand(at) : new Rect2(at, Vector2.Zero);
		}
		return covered;
	}

	private static object? Rectangle(Rect2? r) =>
		r is { } on ? new[] { N(on.Position.X), N(on.Position.Y), N(on.End.X), N(on.End.Y) } : null;

	private static Dictionary<string, object?> Brief(Found one, string? hidden, Rect2? screen) => new()
	{
		["path"] = one.Node.GetPath().ToString(),
		["model"] = one.Model.GetFile(),
		["distance"] = N(one.Distance),
		["notDrawn"] = hidden,
		["screen"] = Rectangle(screen),
	};

	private static Dictionary<string, object?> Full(Found one, string? hidden, Rect2? screen, Camera3D? camera, Vector3 point)
	{
		GeometryInstance3D node = one.Node;
		var body = new Dictionary<string, object?>
		{
			["class"] = node.GetType().Name,
			["path"] = node.GetPath().ToString(),
			["parent"] = $"{node.GetParent()?.GetType().Name} {node.GetParent()?.Name}",
			["model"] = one.Model,
			["mesh"] = one.Mesh is { } m ? $"{m.GetClass()} {m.ResourcePath}{m.ResourceName} #{m.GetInstanceId()}" : null,
			["at"] = V(node.GlobalPosition),
			["guestAt"] = V(Engine_GuestCoords.GodotToGuest(node.GlobalPosition)),
			["box"] = new[] { V(one.Bounds.Position), V(one.Bounds.End) },
			["distance"] = N(one.Distance),
			["visible"] = node.Visible,
			["notDrawn"] = hidden,
			["screen"] = Rectangle(screen),
			["layers"] = $"{node.Layers:X}",
			["casts"] = node.CastShadow.ToString(),
			["range"] = new[]
			{
				N(node.VisibilityRangeBegin), N(node.VisibilityRangeBeginMargin), N(node.VisibilityRangeEnd), N(node.VisibilityRangeEndMargin),
			},
			["rangeDistance"] = camera is null ? null : N(RangeDistance(one, camera)),
			["surfaces"] = Surfaces(one),
			["ambient"] = Ambient(node),
			["lit"] = LitBy(one),
		};
		if (Fade(one, camera) is { } fade)
		{
			body["fade"] = fade;
		}
		if (node is MultiMeshInstance3D batch && NearestCopy(batch, point) is { } copy)
		{
			body["copy"] = copy;
		}
		return body;
	}

	private static List<object?> Surfaces(Found one)
	{
		var rows = new List<object?>();
		var single = one.Node as MeshInstance3D;
		for (int i = 0; i < (one.Mesh?.GetSurfaceCount() ?? 0); i++)
		{
			Material? over = single is not null && i < single.GetSurfaceOverrideMaterialCount() ? single.GetSurfaceOverrideMaterial(i) : null;
			var row = new Dictionary<string, object?>
			{
				["mesh"] = Describe(one.Mesh!.SurfaceGetMaterial(i)),
				["override"] = Describe(over),
			};
			if (over is not null && Engine_HiddenClusters.IsCollapsed(over))
			{
				row["collapsed"] = true;
			}
			if (Engine_ClassicMaterial.Active && single is not null)
			{
				Material? pair = Engine_ClassicTransfer.SurfaceOverride(single, i);
				row["transfer"] = pair is null ? null : ReferenceEquals(pair, over) ? "the override" :
					over is not null && over.HasMeta(Engine_ClassicMaterial.GroupSourceMeta) &&
					ReferenceEquals(over.GetMeta(Engine_ClassicMaterial.GroupSourceMeta).Obj, pair) ? "the override's source" : Describe(pair);
			}
			rows.Add(row);
		}
		if (one.Node.MaterialOverride is { } whole)
		{
			rows.Add(new Dictionary<string, object?> { ["whole"] = Describe(whole) });
		}
		return rows;
	}

	[GeneratedRegex(@"\brender_mode\s+([^;]+);")]
	private static partial Regex RenderModeLine();

	/// <summary>A material in one line: the classic pair, or the shader's file and render mode.</summary>
	private static string? Describe(Material? material)
	{
		if (material is not ShaderMaterial shaded)
		{
			return material?.GetClass();
		}
		string text = Engine_ClassicMaterial.Describe(shaded);
		string threshold = "xr_alpha_threshold";
		if (text.Length == 0)
		{
			string code = shaded.Shader?.Code ?? string.Empty;
			text = $"{(Engine_ClassicMaterial.Active ? "FALLBACK " : "")}{shaded.Shader?.ResourcePath} mode=[{RenderModeLine().Match(code).Groups[1].Value}]";
			threshold = "alpha_scissor_threshold";
		}
		using Variant cut = shaded.GetShaderParameter(threshold);
		return cut.VariantType == Variant.Type.Float ? $"{text} cut={cut.AsSingle():0.###}" : text;
	}

	private static Dictionary<string, object?> Ambient(GeometryInstance3D node)
	{
		string? from = Engine_LevelBakedLighting.TryRuntimeProbe(node, out bool lit, out _, out _, out _)
			? lit ? "runtime" : "runtime, none there"
			: node.HasMeta(Engine_LevelBakedLighting.ProbeMetaName) ? "placement" : null;
		bool any = Engine_ClassicTransfer.ProbeOf(node, out Vector4 r, out Vector4 g, out Vector4 b);
		var row = new Dictionary<string, object?>
		{
			["bakeMode"] = node.HasMeta(Engine_LevelBakedLighting.BakeModeMeta)
				? node.GetMeta(Engine_LevelBakedLighting.BakeModeMeta).AsInt32() : null,
			["probe"] = any ? from ?? "owner" : from ?? "none",
		};
		if (any)
		{
			(row["r"], row["g"], row["b"]) = (V(r), V(g), V(b));
		}
		if (Engine_ClassicMaterial.Active && node is MeshInstance3D single)
		{
			(int first, int rows, bool waiting) = Engine_ClassicTransfer.RowsOf(single);
			(row["prtRow"], row["prtRows"], row["waiting"]) = (first, rows, waiting);
		}
		if (Engine_ClassicTransfer.TreeAmbientOf(node, out Vector4 tree))
		{
			row["tree"] = V(tree);
		}
		return row;
	}

	private static object? LitBy(Found one)
	{
		if (!Engine_ClassicMaterial.Active)
		{
			return null;
		}
		if (Engine_ClassicLitInstances.DescribeOf(one.Node, one.Bounds) is not { } lit)
		{
			return "not lit per instance";
		}
		static string Say(Engine_ClassicLights.Light l) =>
			$"#{l.Index} {(l.Type == 10 ? "dir" : l.Type == 9 ? "spot" : "point")} zone {l.Zone:X} at {l.Position} r {l.Radius:0.##} " +
			$"colour {l.Colour} x {l.Intensity:0.###}";
		var groups = new List<object?>();
		foreach ((int row, List<Engine_ClassicLights.Light> lights) in lit.Groups)
		{
			groups.Add(new Dictionary<string, object?> { ["row"] = row, ["lights"] = lights.ConvertAll(Say) });
		}
		return new Dictionary<string, object?>
		{
			["entity"] = $"{lit.Entity:X8}",
			["record"] = $"{lit.Record:X8}",
			["zone"] = $"{lit.Zone:X}",
			["unpaired"] = lit.Unpaired,
			// None: it draws with the frame's own light.
			["groups"] = groups,
			["leftOut"] = lit.LeftOut.ConvertAll(l => (Engine_ClassicZones.Lights(l.Zone, lit.Zone) ? "" : "other zone ") + Say(l)),
		};
	}

	/// <summary>A tree's or a prop's distance fade as its shader works it out, and the tier the node is.</summary>
	private static Dictionary<string, object?>? Fade(Found one, Camera3D? camera)
	{
		GeometryInstance3D node = one.Node;
		bool banded = Engine_PropFade.TryBandOf(node, out Vector4 fadeIn, out Vector4 fadeOut, out Vector3 centre, out float alpha);
		bool tree = node.HasMeta(Engine_PropDrawRange.TreeBandMeta) || node.HasMeta(Engine_PropDrawRange.TreeFarModelMeta);
		if (!banded && !tree)
		{
			return null;
		}
		var row = new Dictionary<string, object?>
		{
			["in"] = V(fadeIn), ["out"] = V(fadeOut), ["arrival"] = N(alpha),
			["treeBand"] = tree, ["farModel"] = node.HasMeta(Engine_PropDrawRange.TreeFarModelMeta),
			["billboards"] = Engine_TreeReach.BillboardsDrawn,
		};
		if (node is not MultiMeshInstance3D && camera is not null)
		{
			float distance = (node.GlobalTransform * centre).DistanceTo(camera.GlobalPosition);
			row["distance"] = N(distance);
			row["kept"] = N(banded ? Engine_PropFade.BandFactor(fadeIn, fadeOut, distance) : 1f);
		}
		return row;
	}

	/// <summary>The batch's copy whose origin is nearest to the point. Reads the batch back once, which waits for the renderer.</summary>
	private static Dictionary<string, object?>? NearestCopy(MultiMeshInstance3D batch, Vector3 point)
	{
		if (batch.Multimesh is not { TransformFormat: MultiMesh.TransformFormatEnum.Transform3D } copies || copies.InstanceCount == 0)
		{
			return null;
		}
		float[] buffer = copies.Buffer;
		int stride = buffer.Length / copies.InstanceCount;
		if (stride < 12)
		{
			return null;
		}
		(int best, Vector3 bestAt) = NearestOrigin(buffer, stride, batch.GlobalTransform, point);
		float distance = bestAt.DistanceTo(point);
		var row = new Dictionary<string, object?>
		{
			["index"] = best, ["of"] = copies.InstanceCount, ["shown"] = copies.VisibleInstanceCount, ["at"] = V(bestAt), ["distance"] = N(distance),
		};
		if (Engine_PropFade.TryBandOf(batch, out Vector4 fadeIn, out Vector4 fadeOut, out _, out _))
		{
			row["kept"] = N(Engine_PropFade.BandFactor(fadeIn, fadeOut, distance));
		}
		return row;
	}

	/// <summary>The copy of a batch's buffer (rows of a 3x4 transform first) whose origin is nearest to the point.</summary>
	internal static (int Index, Vector3 At) NearestOrigin(float[] buffer, int stride, Transform3D world, Vector3 point)
	{
		int best = -1;
		Vector3 bestAt = default;
		for (int o = 0; o + 12 <= buffer.Length; o += stride)
		{
			Vector3 at = world * new Vector3(buffer[o + 3], buffer[o + 7], buffer[o + 11]);
			if (best < 0 || at.DistanceSquaredTo(point) < bestAt.DistanceSquaredTo(point))
			{
				(best, bestAt) = (o / stride, at);
			}
		}
		return (best, bestAt);
	}

	private static float[]? Numbers(JsonElement request, string key, int count)
	{
		if (!request.TryGetProperty(key, out JsonElement list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() != count)
		{
			return null;
		}
		var values = new float[count];
		for (int i = 0; i < count; i++)
		{
			values[i] = list[i].GetSingle();
		}
		return values;
	}

	/// <summary>Three decimals: the reply is read by a person. JSON has no infinity.</summary>
	private static object N(float value) => float.IsFinite(value) ? Math.Round((double)value, 3) : value.ToString(System.Globalization.CultureInfo.InvariantCulture);

	private static object[] V(Vector3 v) => new[] { N(v.X), N(v.Y), N(v.Z) };

	private static object[] V(Vector4 v) => new[] { N(v.X), N(v.Y), N(v.Z), N(v.W) };
}
