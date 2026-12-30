using System;
using System.Collections.Generic;
using Godot;
using Refii.Host;
using Refii.Models;
using Refii.Textures;

namespace Refii.Entities;

/// <summary>
/// Fable 3's overlay clusters: a character's scars, worn tattoos and Will lines, in the Classic and
/// the Modern renderer.
/// </summary>
/// <remarks>
/// THE TITLE'S RULE. A skinned part's batches name a region, several cluster names joined by `;`.
/// One that says "overlay" anywhere is left out of the ordinary draw; it repeats the skin's
/// triangles, and the part carries a second UV set for it alone. The guest states what lies on
/// them as entries of a region's name hash, an id, textures, a blend mode and two colours
/// (<see cref="HostBridge.GuestOverlayCluster"/>, stated by Fable3/src/hooks/src/appearance_hooks.cpp).
/// Straight after a part's own draw `sub_82CE9308` draws, per entry, the batches one of whose names
/// has the entry's hash and none of whose other names is a cluster a garment covers
/// (`sub_82CA1538`), with the entry's textures on the second UV set. All addresses are the disc
/// build's.
///
/// HERE the body never draws those surfaces (<see cref="Engine_HiddenClusters.Apply"/>), and a
/// child on the body's skeleton draws one copy per entry and matching surface, in the order stated.
/// Geometry is rebuilt only when what is worn changes; a Will line's pulse is two uniforms.
///
/// The title draws the overlays only while the owner's detail level is 2 or finer; here they carry
/// the body's own coarser levels instead.
/// </remarks>
public static class Engine_OverlayClusters
{
	public const string NodeName = "OverlayClusters";

	private static readonly StringName GlowName = "overlay_glow";
	private static readonly StringName ColourRootName = "overlay_colour_root";
	private static readonly StringName ClassicColourName = Engine_ClassicBlockFable3.OverlayColour;
	private static readonly StringName ClassicGlowName = "ps_g_SelfIllumColour";
	private static readonly StringName TintName = "entity_tint";

	private const string BlendShaderPath = "res://src/Engine/material/standard_material_overlay.gdshader";
	private const string AddShaderPath = "res://src/Engine/material/standard_material_overlay_add.gdshader";

	/// <summary>One drawn entry: its material and the entry it came from.</summary>
	private readonly record struct Drawn(ShaderMaterial Material, int Entry);

	private sealed class Held
	{
		public required uint Entity;
		public required MeshInstance3D Body;
		public required ArrayMesh Source;
		public required int[] Surfaces;
		public MeshInstance3D? Child;
		public uint Generation = HostBridge.StatedUnchangedSentinel;
		public HostBridge.GuestOverlayCluster[] Entries = Array.Empty<HostBridge.GuestOverlayCluster>();
		public readonly List<Drawn> Drawn = new();
		public readonly Dictionary<uint, HashSet<string>?> Covered = new();
		public Skin? Skin;
		public bool Classic;
		public bool Dirty;
	}

	private static readonly Dictionary<ulong, Held> Bodies = new();
	private static readonly List<ulong> Gone = new();

	// ---- the rule ------------------------------------------------------------------------------

	/// <summary>The surfaces, of the first 128, whose region the ordinary draw leaves out; none in Fable 2.</summary>
	public static UInt128 RegionMask(string[] regions) =>
		Engine_ClassicTokensFable3.Active ? OverlayMask(regions) : UInt128.Zero;

	internal static UInt128 OverlayMask(string[] regions)
	{
		UInt128 mask = UInt128.Zero;
		for (int s = 0; s < regions.Length && s < 128; s++)
		{
			if (Engine_MdlGeometry.IsOverlayRegion(regions[s]))
			{
				mask |= UInt128.One << s;
			}
		}
		return mask;
	}

	/// <summary>
	/// Whether an entry for the cluster hashing to <paramref name="key"/> draws the batches of
	/// <paramref name="region"/>, on a part with these clusters covered (`sub_82CA1538`).
	/// </summary>
	public static bool Draws(string region, uint key, HashSet<string>? covered)
	{
		if (!Engine_MdlGeometry.IsOverlayRegion(region))
		{
			return false;
		}
		bool named = false;
		foreach (string token in region.Split(';', StringSplitOptions.RemoveEmptyEntries))
		{
			named |= Engine_MdlEngine47.Crc32Lh(token) == key;
			if (covered is not null && !Engine_MdlGeometry.IsOverlayRegion(token) && covered.Contains(token))
			{
				return false;
			}
		}
		return named;
	}

	/// <summary>Whether two statements draw the same surfaces with the same textures, so that only the colours differ.</summary>
	internal static bool SameShape(HostBridge.GuestOverlayCluster[] a, HostBridge.GuestOverlayCluster[] b)
	{
		if (a.Length != b.Length)
		{
			return false;
		}
		for (int i = 0; i < a.Length; i++)
		{
			if (a[i].Region != b[i].Region || a[i].Id != b[i].Id || a[i].Part != b[i].Part ||
				a[i].Diffuse != b[i].Diffuse || a[i].Normal != b[i].Normal || a[i].Mode != b[i].Mode)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>The colour word's bytes, B G R A in memory order and read big-endian, as r, g, b in 0..1.</summary>
	internal static Vector3 ColourOf(uint word) =>
		new Vector3((word >> 8) & 0xFF, (word >> 16) & 0xFF, word >> 24) / 255f;

	// ---- the bodies ----------------------------------------------------------------------------

	/// <summary>
	/// Takes a body whose mesh has just been set; one whose mesh has no overlay region is let go.
	/// Main thread.
	/// </summary>
	public static void Adopt(uint entity, MeshInstance3D body, Mesh? mesh)
	{
		ulong id = body.GetInstanceId();
		if (Bodies.Remove(id, out Held? before))
		{
			Free(before);
		}
		if (!Engine_ClassicTokensFable3.Active || entity == 0 || mesh is not ArrayMesh source)
		{
			return;
		}
		string[] regions = Engine_MdlMesh.SurfaceRegions(source);
		var surfaces = new List<int>();
		for (int s = 0; s < regions.Length; s++)
		{
			if (Engine_MdlGeometry.IsOverlayRegion(regions[s]))
			{
				surfaces.Add(s);
			}
		}
		if (surfaces.Count != 0)
		{
			Bodies[id] = new Held { Entity = entity, Body = body, Source = source, Surfaces = surfaces.ToArray() };
		}
	}

	/// <summary>The node drawing <paramref name="body"/>'s overlays, to be lit as the body is; null when it has none.</summary>
	public static MeshInstance3D? Of(GeometryInstance3D body) =>
		Bodies.Count != 0 && Bodies.TryGetValue(body.GetInstanceId(), out Held? held) && Alive(held.Child) ? held.Child : null;

	/// <summary>
	/// Follows the guest's statements, once a frame. <paramref name="light"/> lights a new node as
	/// its body is lit. Main thread.
	/// </summary>
	public static void Pump(Action<GeometryInstance3D> light)
	{
		if (Bodies.Count == 0)
		{
			return;
		}
		foreach ((ulong id, Held held) in Bodies)
		{
			if (!GodotObject.IsInstanceValid(held.Body))
			{
				Gone.Add(id);
				continue;
			}
			Step(held, light);
		}
		foreach (ulong id in Gone)
		{
			Bodies.Remove(id);
		}
		Gone.Clear();
	}

	private static void Step(Held held, Action<GeometryInstance3D> light)
	{
		if (HostBridge.GetEntityOverlayClusters(held.Entity, ref held.Generation) is { } stated)
		{
			held.Dirty |= !SameShape(held.Entries, stated);
			held.Entries = stated;
			if (!held.Dirty)
			{
				Colour(held);
			}
		}
		if (held.Entries.Length == 0)
		{
			if (held.Child is not null)
			{
				Free(held);
			}
			held.Dirty = false;
			return;
		}

		Skin? skin = held.Body.Skin;
		held.Dirty |= !ReferenceEquals(skin, held.Skin) || held.Classic != Engine_ClassicMaterial.Active || CoverMoved(held);
		if (held.Dirty && skin is not null && held.Body.GetNodeOrNull(held.Body.Skeleton) is { } skeleton)
		{
			Build(held, skin, skeleton, light);
		}
		if (Alive(held.Child))
		{
			Follow(held.Body, held.Child!);
		}
	}

	/// <summary>The body's layers, fade and tint. Only a change is written.</summary>
	private static void Follow(MeshInstance3D body, MeshInstance3D child)
	{
		if (child.Layers != body.Layers)
		{
			Refii.Lighting.Engine_LightZones.StateEntityLayers(child, body.Layers);
		}
		(float fade, _) = Engine_EntityAppearance.FadeOf(body);
		if (child.Transparency != fade)
		{
			child.Transparency = fade;
		}
		bool shown = Engine_EntityAppearance.IsSubmitted(body);
		if (child.Visible != shown)
		{
			child.Visible = shown;
		}
		Variant tint = body.GetInstanceShaderParameter(TintName);
		if (!child.GetInstanceShaderParameter(TintName).Equals(tint))
		{
			child.SetInstanceShaderParameter(TintName, tint);
		}
	}

	/// <summary>Whether a garment now covers other clusters of a part than when the overlays were built.</summary>
	private static bool CoverMoved(Held held)
	{
		foreach ((uint part, HashSet<string>? covered) in held.Covered)
		{
			if (!ReferenceEquals(Engine_HiddenClusters.CoveredOn(held.Entity, part), covered))
			{
				return true;
			}
		}
		return false;
	}

	// ---- the draws -----------------------------------------------------------------------------

	private static void Build(Held held, Skin skin, Node skeleton, Action<GeometryInstance3D> light)
	{
		string[] regions = Engine_MdlMesh.SurfaceRegions(held.Source);
		int[] surfaceParts = held.Source.HasMeta(Engine_MdlComposite.SurfacePartsMetaName)
			? held.Source.GetMeta(Engine_MdlComposite.SurfacePartsMetaName).AsInt32Array()
			: Array.Empty<int>();
		uint[] partHashes = held.Source.HasMeta(Engine_MdlComposite.PartHashesMetaName)
			? Array.ConvertAll(held.Source.GetMeta(Engine_MdlComposite.PartHashesMetaName).AsInt64Array(), v => unchecked((uint)v))
			: Array.Empty<uint>();

		var mesh = new ArrayMesh();
		var drawn = new List<Drawn>();
		held.Covered.Clear();
		bool waiting = false;
		bool classic = Engine_ClassicMaterial.Active;
		for (int e = 0; e < held.Entries.Length; e++)
		{
			HostBridge.GuestOverlayCluster entry = held.Entries[e];
			foreach (int s in held.Surfaces)
			{
				int index = s < surfaceParts.Length ? surfaceParts[s] : -1;
				uint part = index >= 0 && index < partHashes.Length ? partHashes[index] : 0u;
				if (!held.Covered.TryGetValue(part, out HashSet<string>? covered))
				{
					covered = Engine_HiddenClusters.CoveredOn(held.Entity, part);
					held.Covered[part] = covered;
				}
				if ((entry.Part != 0u && part != 0u && entry.Part != part) || !Draws(regions[s], entry.Region, covered))
				{
					continue;
				}
				ShaderMaterial? material = MaterialOf(entry, held.Source.SurfaceGetMaterial(s), classic, out bool later);
				waiting |= later;
				if (material is null)
				{
					continue;
				}
				Godot.Collections.Array arrays = Engine_MdlSurfaceArrays.Of(held.Source, s);
				if (classic)
				{
					SecondUvStream(arrays);
				}
				int added = Engine_MdlSurfaceArrays.Add(
					mesh, Mesh.PrimitiveType.Triangles, arrays, Engine_MdlMesh.SurfaceLods(held.Source, s));
				if (added < 0)
				{
					continue;
				}
				// In the order the guest draws them, above the body's own blended surfaces.
				material.RenderPriority = Math.Min(1 + e, (int)Material.RenderPriorityMax);
				mesh.SurfaceSetMaterial(added, material);
				drawn.Add(new Drawn(material, e));
			}
		}
		if (waiting)
		{
			// A stage is still compiling: what stands keeps standing until the next frame asks again.
			return;
		}

		held.Dirty = false;
		held.Skin = skin;
		held.Classic = classic;
		held.Drawn.Clear();
		held.Drawn.AddRange(drawn);
		if (drawn.Count == 0)
		{
			Free(held);
			return;
		}
		if (!Alive(held.Child))
		{
			held.Child = new MeshInstance3D
			{
				Name = NodeName,
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			};
			held.Body.AddChild(held.Child);
		}
		held.Child!.Mesh = mesh;
		held.Child.Skin = skin;
		held.Child.Skeleton = held.Child.GetPathTo(skeleton);
		Colour(held);
		light(held.Child);
	}

	/// <summary>The translated overlay stages read the second UV set as TEXCOORD3, which is CUSTOM0 here.</summary>
	private static void SecondUvStream(Godot.Collections.Array arrays)
	{
		Vector2[] uvs = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
		var lanes = new float[uvs.Length * 4];
		for (int v = 0; v < uvs.Length; v++)
		{
			lanes[v * 4] = uvs[v].X;
			lanes[v * 4 + 1] = uvs[v].Y;
		}
		arrays[(int)Mesh.ArrayType.Custom0] = lanes;
	}

	private static ShaderMaterial? MaterialOf(
		HostBridge.GuestOverlayCluster entry, Material? part, bool classic, out bool later)
	{
		later = false;
		if (Load(entry.Diffuse, TexSemantic.Albedo) is not { } diffuse)
		{
			return null;
		}
		Texture2D? normal = Load(entry.Normal, TexSemantic.Normal);
		if (classic && part is ShaderMaterial skin && skin.HasMeta(Engine_ClassicMaterial.ClassicMeta))
		{
			return Engine_ClassicMaterial.OverlayCluster(skin, diffuse, normal, entry.Mode, out later);
		}

		var material = new ShaderMaterial { Shader = GD.Load<Shader>(entry.Mode == 3 ? AddShaderPath : BlendShaderPath) };
		material.SetShaderParameter("albedo_tex", diffuse);
		if (normal is not null)
		{
			material.SetShaderParameter("normal_tex", normal);
			material.SetShaderParameter("has_normal", true);
		}
		material.SetShaderParameter("overlay_red_coverage", entry.Mode is 0 or 1);
		material.SetShaderParameter("overlay_blend", entry.Mode switch { 0 => 1, 3 => 2, _ => 0 });
		return material;
	}

	private static Texture2D? Load(uint hash, TexSemantic semantic) =>
		hash != 0u && Engine_TexPathIndex.Resolve(hash) is { Length: > 0 } path
			? Engine_TexLibrary.Get(path, semantic, Engine_BnkMeshLoader.ReadBytes, out _)
			: null;

	private static void Colour(Held held)
	{
		foreach (Drawn drawn in held.Drawn)
		{
			HostBridge.GuestOverlayCluster entry = held.Entries[drawn.Entry];
			Vector3 colour = ColourOf(entry.Colour);
			var glow = new Vector3(entry.GlowR, entry.GlowG, entry.GlowB);
			if (held.Classic && drawn.Material.HasMeta(Engine_ClassicMaterial.ClassicMeta))
			{
				Engine_ClassicMaterial.SetWithVariants(drawn.Material, ClassicColourName, new Vector4(colour.X, colour.Y, colour.Z, 0f));
				Engine_ClassicMaterial.SetWithVariants(drawn.Material, ClassicGlowName, new Vector4(glow.X, glow.Y, glow.Z, 0f));
			}
			else
			{
				drawn.Material.SetShaderParameter(ColourRootName,
					new Vector3(MathF.Sqrt(colour.X), MathF.Sqrt(colour.Y), MathF.Sqrt(colour.Z)));
				drawn.Material.SetShaderParameter(GlowName, glow);
			}
		}
	}

	private static bool Alive(Node? node) => node is not null && GodotObject.IsInstanceValid(node);

	private static void Free(Held held)
	{
		if (Alive(held.Child))
		{
			held.Child!.QueueFree();
		}
		held.Child = null;
		held.Drawn.Clear();
	}
}
