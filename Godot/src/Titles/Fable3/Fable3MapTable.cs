namespace Refii.Titles.Fable3;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using Refii.Host;
using Refii.Models;

/// <summary>
/// Fable 3's map tables — the world map (GUI.ToggleWorldMap) and the town map
/// (GUI.ToggleTownMapPrototype) — drawn from what the guest states
/// (Fable3/src/hooks/src/map_table_hooks.cpp, read by RefiiHostGetFable3MapTable).
/// </summary>
/// <remarks>
/// THE GUEST PRESENTS A SCENE OF ITS OWN. Each map builds its table in a render scene its holder
/// owns and, while it is up, hands the engine that scene and its camera in place of the world's
/// (sub_8292AEA8 -> sub_822E26D0); the world is not drawn under it. So the table stands in its
/// own world here, full screen over Godot's, looking through the holder's camera, and the world
/// is back the moment the guest un-presents.
///
/// EACH PIECE IS A MESH THE GUEST ADDED to that scene (sub_8292AF98: the model's resource id at
/// message +112, its orientation, position and scale), moved by the commands its map entity sends
/// when they change (sub_821F5110: 3 position and orientation, 6 scale, 15 tint, 14 alpha). The
/// model comes through the props index and the `game://` loader every world mesh does.
///
/// The input is the guest's: the map's Lua (WorldMap:ProcessGameAction) moves the camera and the
/// pieces, and this view follows. The keyboard and mouse reach it as the pad does, by the PC
/// build's map bindings (<see cref="Fable3Input.MapUp"/>).
///
/// THE CLOSE IS THE GUEST'S TOO. B (the right button, Escape) is the map's cancel: its Lua steps
/// out one view at a time, asks its own questions and at the top calls WorldMap.Exit; START is its
/// exit to the game. Both stand behind the map's own gates (the back-out ability among them). The
/// host's own close request is the guest tick action `world-map:close:&lt;p&gt;`
/// (Fable3/src/hooks/src/world_map_close.cpp), that same WorldMap.Exit on the map's mode. Never
/// GUI.ToggleWorldMap: with the map up it only pops the mode, and the scene stays presented with
/// no input left to reach it.
/// </remarks>
public partial class Fable3MapTable : SubViewportContainer
{
	public const int HeaderWords = 14;
	public const int RowWords = 18;
	private const int MaxRows = 2048;

	private sealed class Piece
	{
		public required MeshInstance3D Node;
		public uint Model;
		public long Seen;
		public bool HasVisualState;
		public Transform3D LastTransform;
		public bool LastVisible;
		public float LastTransparency;
		public Vector4 LastTint;
		public StandardMaterial3D[] Dressed = Array.Empty<StandardMaterial3D>();
		public Color[] Stated = Array.Empty<Color>();
	}

	private readonly uint[] _words = new uint[HeaderWords + MaxRows * RowWords];
	private readonly uint[] _placed = new uint[MaxRows * RowWords];
	private int _placedRows = -1;
	private bool _meshArrived;
	private readonly Dictionary<uint, Piece> _pieces = new();
	private readonly List<uint> _gone = new();
	private readonly Dictionary<uint, Mesh?> _meshes = new();
	private readonly HashSet<uint> _loading = new();
	private readonly ConcurrentQueue<(uint Hash, Mesh? Mesh)> _loaded = new();
	private readonly HashSet<uint> _reported = new();
	private SubViewport _viewport = null!;
	private Node3D _root = null!;
	private Camera3D _camera = null!;
	private Fable3MapPresence _presence;

	/// <summary>
	/// Whether the guest presents a map table now (its scene in place of the world, sub_8292AEA8):
	/// the map has the pad — B backs out (GAME_ACTION_WORLD_MAP_CANCEL), so the keys take their menu meanings.
	/// </summary>
	public static bool Presented { get; private set; }

	/// <summary>
	/// A world map scene still presented after its game mode left (<see cref="Fable3WorldMapMode.Stranded"/>):
	/// nothing of the guest's reads the map's input any more, so the keys go back to the game under it.
	/// </summary>
	public static bool Stranded => Fable3WorldMapMode.Stranded(Presented);

	/// <summary>
	/// Whether a presented table shows all its pieces: none waits for its model, for a frame at least
	/// (the frame that places a model has not drawn it yet).
	/// </summary>
	public static bool Whole { get; private set; }

	private int _whole;

	private uint _serial = uint.MaxValue;
	private long _frames;
	private bool _bridgeMissing;

	public override void _Ready()
	{
		// Anchors AND offsets, as Fable3Canvas: anchors alone leave the container 0×0 under the
		// CanvasLayer and its stretched viewport 2×2 — nothing rendered.
		SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		MouseFilter = MouseFilterEnum.Ignore;
		Stretch = true;
		Visible = false;

		_viewport = new SubViewport
		{
			Name = "Table",
			OwnWorld3D = true,
			TransparentBg = false,
			HandleInputLocally = false,
			RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
		};
		AddChild(_viewport);

		_root = new Node3D { Name = "Root" };
		_viewport.AddChild(_root);
		_camera = new Camera3D { Name = "MapCamera", Current = true };
		_root.AddChild(_camera);

		// The guest lights its table through render objects of its own (the component's Lights,
		// sub_824CDF40, and the holder's sun message, sub_8292B100) that no feed states yet; until
		// one does, a plain key light and fill so the pieces read.
		_root.AddChild(new WorldEnvironment
		{
			Name = "Environment",
			Environment = new Godot.Environment
			{
				BackgroundMode = Godot.Environment.BGMode.Color,
				BackgroundColor = Colors.Black,
				AmbientLightSource = Godot.Environment.AmbientSource.Color,
				AmbientLightColor = new Color(1.2f, 1.2f, 1.2f),
			},
		});
		_root.AddChild(new DirectionalLight3D
		{
			Name = "Key",
			RotationDegrees = new Vector3(-55f, 30f, 0f),
			LightEnergy = 1.6f,
		});
	}

	public override void _Process(double delta)
	{
		// The container covers the window: its parent is a CanvasLayer, not a Control, so nothing
		// else resizes it when the window does.
		Vector2 cover = GetViewportRect().Size;
		if (Size != cover && cover.X > 0f && cover.Y > 0f)
		{
			Position = Vector2.Zero;
			Size = cover;
		}

		// A model that finishes loading stays owed a placing until one happens: the frame it lands
		// on may be one this method leaves early.
		while (_loaded.TryDequeue(out (uint Hash, Mesh? Mesh) done))
		{
			_loading.Remove(done.Hash);
			_meshes[done.Hash] = done.Mesh;
			_meshArrived = true;
		}

		Warm();

		// One frame with nothing owed may be the one that asked for the models; the second has drawn them.
		_whole = _presence.Up && _loading.Count == 0 && _pieces.Count > 0 && !_meshArrived ? _whole + 1 : 0;
		Whole = _whole > 1;

		// Between two guest frames nothing changed: the table stands as the last read left it, up
		// or down. (Never by the holder alone: it names whose pieces these are and outlives the close.)
		if (_frames > 0 &&
			Refii.Core.Engine_GuestFrame.Frame != 0u &&
			!Refii.Core.Engine_GuestFrame.Changed)
		{
			Present(_presence.Up);
			return;
		}

		uint words = Read();
		uint holder = words >= HeaderWords ? _words[0] : 0u;
		bool holderChanged = _presence.Read(holder);
		if (holder == 0u)
		{
			if (_frames == 0)
			{
				_frames = 1;
			}
			Present(false);
			return;
		}

		if (holderChanged)
		{
			Clear();
			_serial = uint.MaxValue;
		}
		Present(true);

		if (_words[1] != 0u)
		{
			PlaceCamera();
		}

		// The serial moves only when the SET of objects does. The guest moves, tints and fades an
		// object it has already stated by patching its row (refii_bridge_scene_object_patch), and
		// those leave the serial alone: skipping by it froze every piece as it stood when the set
		// last changed — the land at whatever its fade-in had reached, or not there at all when its
		// model was still loading. So the rows themselves say whether there is anything to place.
		bool serialChanged = _words[12] != _serial;
		int rows = Math.Min(Math.Min((int)_words[13], MaxRows), (int)((words - HeaderWords) / RowWords));
		if (!RowsMoved(_words, _placed, ref _placedRows, rows) &&
			!serialChanged && !_meshArrived && !holderChanged && _pieces.Count > 0)
		{
			return;
		}
		_meshArrived = false;

		++_frames;
		if (serialChanged)
		{
			_serial = _words[12];
			GD.Print($"[map-table] holder {holder:X8}: {rows} meshes, camera {(_words[1] != 0u ? "stated" : "not stated")}");
		}
		for (int i = 0; i < rows; i++)
		{
			Place(HeaderWords + i * RowWords);
		}

		_gone.Clear();
		foreach ((uint id, Piece piece) in _pieces)
		{
			if (piece.Seen != _frames)
			{
				piece.Node.QueueFree();
				_gone.Add(id);
			}
		}
		foreach (uint id in _gone)
		{
			_pieces.Remove(id);
		}
	}

	/// <summary>
	/// True when the <paramref name="rows"/> rows after the header of <paramref name="words"/> differ
	/// from the ones kept in <paramref name="placed"/> (<paramref name="placedRows"/> of them), and
	/// keeps the new ones. Any word counts: a patched transform, tint or alpha as much as a new row.
	/// </summary>
	public static bool RowsMoved(uint[] words, uint[] placed, ref int placedRows, int rows)
	{
		int count = rows * RowWords;
		ReadOnlySpan<uint> now = words.AsSpan(HeaderWords, count);
		if (rows == placedRows && now.SequenceEqual(placed.AsSpan(0, count)))
		{
			return false;
		}
		now.CopyTo(placed);
		placedRows = rows;
		return true;
	}

	private uint Read()
	{
		if (_bridgeMissing || !HostBridge.IsGuestUp)
		{
			return 0u;
		}
		try
		{
			return Fable3Bridge.GetMapTableWords(_words);
		}
		catch (EntryPointNotFoundException)
		{
			_bridgeMissing = true;
			return 0u;
		}
	}

	private void Present(bool on)
	{
		if (Visible == on)
		{
			return;
		}
		Visible = on;
		Presented = on;
		Fable3WorldMapMode.ScenePresented(on);
		if (on)
		{
			ReportWarm();
			foreach (MeshInstance3D node in _warmNodes)
			{
				node.Visible = false;
			}
		}
		_viewport.RenderTargetUpdateMode = on ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
		GD.Print(on ? $"[map-table] holder {_presence.Holder:X8} presented" : $"[map-table] holder {_presence.Holder:X8} no longer presented");
	}

	// ---- READY BEFORE THE FIRST OPEN (Fable3MapWarmup) ----------------------------------------------

	private readonly ConcurrentQueue<(uint Hash, Mesh Mesh)> _warmLoaded = new();
	private readonly LinkedList<(Mesh Mesh, Fable3MapWarmup.Kind[] Kinds)> _warmWaiting = new();
	private readonly HashSet<Fable3MapWarmup.Kind> _warmKinds = new();
	private readonly HashSet<Refii.Ui.Engine_UiStageMaterial.Shading> _warmShaders = new();
	private readonly List<MeshInstance3D> _warmNodes = new();
	private readonly System.Threading.CancellationTokenSource _warmStop = new();
	private bool _warmAsked;
	private bool _warmPipelines;
	private bool _warmReported;
	private int _warmModels;
	private volatile int _warmTotal = -1;

	/// <summary>
	/// One frame of making the map ready: from the first loading screen on, its models load one at a
	/// time off the main thread, and the first of each surface kind stands on the table, unseen, so the
	/// renderer compiles its pipelines. The pieces stay: their materials keep the shaders alive.
	/// </summary>
	private void Warm()
	{
		bool covered = Refii.Game.GameWorld.CoverHeld;
		if (!_warmAsked)
		{
			if (!covered || Presented || !HostBridge.IsGuestUp)
			{
				return;
			}
			_warmAsked = true;
			_warmPipelines = Refii.Core.Engine_RefiiConfig.Bool(
				Refii.Core.Engine_RefiiConfig.Read(out _), Engine_PipelineWarmup.ConfigKey, true);
			System.Threading.CancellationToken stop = _warmStop.Token;
			System.Threading.Tasks.Task.Run(() => LoadAhead(stop));
		}

		// A few a frame: under a loading screen a frame's length is not seen, in play it is.
		int most = covered ? 8 : 1;
		for (int i = 0; i < most && _warmLoaded.TryDequeue(out (uint Hash, Mesh Mesh) done); ++i)
		{
			++_warmModels;
			if (!_meshes.TryGetValue(done.Hash, out Mesh? known) || known is null)
			{
				_meshes[done.Hash] = done.Mesh;
			}
			if (_warmPipelines)
			{
				var kinds = new Fable3MapWarmup.Kind[done.Mesh.GetSurfaceCount()];
				for (int surface = 0; surface < kinds.Length; ++surface)
				{
					kinds[surface] = new Fable3MapWarmup.Kind(
						Refii.Ui.Engine_UiStageMaterial.ShadingOf(done.Mesh, surface),
						done.Mesh is ArrayMesh array ? (ulong)array.SurfaceGetFormat(surface) : 0ul,
						done.Mesh is ArrayMesh shape ? (int)shape.SurfaceGetPrimitiveType(surface) : 0);
				}
				_warmWaiting.AddLast((done.Mesh, kinds));
			}
		}

		// Not while the table is up: what stands on it then is the guest's.
		int placed = 0;
		for (LinkedListNode<(Mesh Mesh, Fable3MapWarmup.Kind[] Kinds)>? node = _warmWaiting.First;
			node is not null && placed < most && !Presented;)
		{
			LinkedListNode<(Mesh Mesh, Fable3MapWarmup.Kind[] Kinds)>? next = node.Next;
			Fable3MapWarmup.Step step = Fable3MapWarmup.Admit(node.Value.Kinds, _warmKinds, _warmShaders, covered);
			if (step == Fable3MapWarmup.Step.Place)
			{
				Stand(node.Value.Mesh, node.Value.Kinds);
				++placed;
			}
			if (step != Fable3MapWarmup.Step.Wait)
			{
				_warmWaiting.Remove(node);
			}
			node = next;
		}

		if (_warmModels == _warmTotal)
		{
			ReportWarm();
		}
	}

	private void Stand(Mesh mesh, Fable3MapWarmup.Kind[] kinds)
	{
		// Half see-through: the renderer then makes the pipelines of a piece that fades as well as those
		// of one that stands.
		var node = new MeshInstance3D { Name = $"Warm_{_warmNodes.Count}", Mesh = mesh, Transparency = 0.5f };
		Refii.Ui.Engine_UiStageMaterial.Dress(node, mesh);
		_root.AddChild(node);
		_warmNodes.Add(node);
		foreach (Fable3MapWarmup.Kind kind in kinds)
		{
			_warmKinds.Add(kind);
			_warmShaders.Add(kind.Shader);
		}
	}

	/// <summary>Off the main thread: every model of the map tables, in <see cref="Fable3MapWarmup.Order"/>.</summary>
	private void LoadAhead(System.Threading.CancellationToken stop)
	{
		int loaded = 0;
		try
		{
			foreach (string path in Fable3MapWarmup.Order(
				Refii.Level.Engine_PropModelIndex.PathsUnder(Fable3MapWarmup.Models)))
			{
				if (stop.IsCancellationRequested)
				{
					return;
				}
				uint hash = Refii.Level.Engine_PropModelIndex.PathHash(path);
				if (Refii.Level.Engine_PropModelIndex.Resolve(hash, Array.Empty<string>()) is string named &&
					ResourceLoader.Load<Mesh>(Engine_BnkMeshLoader.PathPrefix + named, "Mesh") is { } mesh &&
					mesh.GetSurfaceCount() > 0)
				{
					++loaded;
					_warmLoaded.Enqueue((hash, mesh));
				}
			}
		}
		catch (Exception exception)
		{
			GD.Print($"[map-table] loading ahead stopped: {exception.Message}");
		}
		_warmTotal = loaded;
	}

	/// <summary>One line, when all is loaded or the map opens first: what was ready.</summary>
	private void ReportWarm()
	{
		if (_warmReported)
		{
			return;
		}
		_warmReported = true;
		GD.Print($"[map-table] ready beforehand: {_warmModels} model(s){(_warmModels == _warmTotal ? "" : " so far")}, " +
			$"{_warmKinds.Count} surface kind(s) of {_warmShaders.Count} shader(s), " +
			$"{_warmWaiting.Count} model(s) waiting for a loading screen");
	}

	public override void _ExitTree()
	{
		_warmStop.Cancel();
		Whole = false;
	}

	private void Clear()
	{
		foreach (Piece piece in _pieces.Values)
		{
			piece.Node.QueueFree();
		}
		_pieces.Clear();
	}

	private float F(int at) => BitConverter.UInt32BitsToSingle(_words[at]);

	/// <summary>The D3D rows of a unit quaternion (x, y, z, w): row r is the image of basis axis r.</summary>
	private static (Vector3 R0, Vector3 R1, Vector3 R2) Rows(float x, float y, float z, float w)
	{
		float n = x * x + y * y + z * z + w * w;
		if (!float.IsFinite(n) || n < 1e-6f)
		{
			return (new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f));
		}
		float s = 2f / n;
		return (
			new Vector3(1f - s * (y * y + z * z), s * (x * y + w * z), s * (x * z - w * y)),
			new Vector3(s * (x * y - w * z), 1f - s * (x * x + z * z), s * (y * z + w * x)),
			new Vector3(s * (x * z + w * y), s * (y * z - w * x), 1f - s * (x * x + y * y)));
	}

	/// <summary>The holder's camera: forward is its quaternion's row 1, up its row 2 (sub_82274210's
	/// rows are forward x up, forward, up); the guest states the vertical fov, Godot's default axis.</summary>
	private void PlaceCamera()
	{
		var position = new Vector3(F(2), F(3), F(4));
		(Vector3 _, Vector3 forward, Vector3 up) = Rows(F(5), F(6), F(7), F(8));
		Vector3 eye = ToGodot(position);
		Vector3 back = -ToGodot(forward).Normalized();
		Vector3 y = ToGodot(up);
		y = (y - back * y.Dot(back)).Normalized();
		if (!eye.IsFinite() || !back.IsFinite() || !y.IsFinite() || y.LengthSquared() < 0.5f)
		{
			return;
		}
		_camera.GlobalTransform = new Transform3D(new Basis(y.Cross(back), y, back), eye);

		float fov = Mathf.RadToDeg(F(9));
		if (fov > 1f && fov < 179f)
		{
			_camera.Fov = fov;
		}
		float near = F(10), far = F(11);
		if (near > 0f && far > near)
		{
			_camera.Near = near;
			_camera.Far = far;
		}
	}

	private void Place(int at)
	{
		uint id = _words[at];
		uint model = _words[at + 1];
		if (MeshOf(model) is not { } mesh)
		{
			if (_pieces.TryGetValue(id, out Piece? waiting))
			{
				waiting.Seen = _frames;
			}
			return;
		}

		if (!_pieces.TryGetValue(id, out Piece? piece))
		{
			var node = new MeshInstance3D { Name = $"Piece_{id:X}" };
			_root.AddChild(node);
			piece = new Piece { Node = node };
			_pieces[id] = piece;
		}
		piece.Seen = _frames;
		if (piece.Model != model || piece.Node.Mesh != mesh)
		{
			piece.Model = model;
			piece.Node.Mesh = mesh;
			Dress(piece, mesh);
		}

		// World = scale * (file x R0 + file y R1 + file z R2) + position; a Godot model point q is
		// the file's (q.x, -q.z, q.y) and a guest world point goes to Godot as (-x, z, y).
		(Vector3 r0, Vector3 r1, Vector3 r2) = Rows(F(at + 5), F(at + 6), F(at + 7), F(at + 8));
		var position = new Vector3(F(at + 9), F(at + 10), F(at + 11));
		float scale = F(at + 12);
		if (!float.IsFinite(scale) || scale <= 0f)
		{
			scale = 1f;
		}
		Vector3 Guest(Vector3 file) => (r0 * file.X + r1 * file.Y + r2 * file.Z) * scale + position;
		Vector3 origin = ToGodot(position);
		var basis = new Basis(
			ToGodot(Guest(new Vector3(1f, 0f, 0f))) - origin,
			ToGodot(Guest(new Vector3(0f, 0f, 1f))) - origin,
			ToGodot(Guest(new Vector3(0f, -1f, 0f))) - origin);
		if (!origin.IsFinite())
		{
			if (!piece.HasVisualState || piece.LastVisible)
			{
				piece.Node.Visible = false;
				piece.LastVisible = false;
				piece.HasVisualState = true;
			}
			return;
		}

		var targetTransform = new Transform3D(basis, origin);
		float alpha = Math.Clamp(F(at + 17), 0f, 1f);
		bool wantVisible = alpha > 0f;
		float wantTransparency = alpha < 0.99609375f ? 1f - alpha : 0f;
		var wantTint = new Vector4(F(at + 13), F(at + 14), F(at + 15), F(at + 16));
		if (!piece.HasVisualState || !piece.LastTransform.IsEqualApprox(targetTransform))
		{
			piece.Node.Transform = targetTransform;
			piece.LastTransform = targetTransform;
		}
		if (!piece.HasVisualState || piece.LastVisible != wantVisible)
		{
			piece.Node.Visible = wantVisible;
			piece.LastVisible = wantVisible;
		}
		if (!piece.HasVisualState || MathF.Abs(piece.LastTransparency - wantTransparency) > 1e-4f)
		{
			piece.Node.Transparency = wantTransparency;
			piece.LastTransparency = wantTransparency;
		}
		if (!piece.HasVisualState || !piece.LastTint.IsEqualApprox(wantTint))
		{
			for (int surface = 0; surface < piece.Dressed.Length; ++surface)
			{
				StandardMaterial3D material = piece.Dressed[surface];
				material.AlbedoColor = Tinted(piece.Stated[surface], wantTint);
				if (material.EmissionEnabled)
				{
					material.Emission = Tinted(Colors.White, wantTint);
				}
			}
			piece.LastTint = wantTint;
		}
		piece.HasVisualState = true;
	}

	/// <summary>
	/// The table stands in a world of its own, and the world's materials are lit by the LEVEL's
	/// state — its baked light, light table, fog and interior terms, all global — which is the
	/// hub's or the camp's under the map, never the table's. So each surface takes the lit
	/// material a GUI stage gives a model (Engine_UiStageMaterial), under this world's own lights.
	/// </summary>
	private static void Dress(Piece piece, Mesh mesh)
	{
		Refii.Ui.Engine_UiStageMaterial.Dress(piece.Node, mesh);
		int surfaces = mesh.GetSurfaceCount();
		piece.Dressed = new StandardMaterial3D[surfaces];
		piece.Stated = new Color[surfaces];
		for (int surface = 0; surface < surfaces; ++surface)
		{
			var material = (StandardMaterial3D)piece.Node.GetSurfaceOverrideMaterial(surface);
			piece.Dressed[surface] = material;
			piece.Stated[surface] = material.AlbedoColor;
		}

		// The tint is the material's now: state it again on the new ones.
		piece.LastTint = new Vector4(float.NaN, float.NaN, float.NaN, float.NaN);
	}

	/// <summary>
	/// A surface colour under the map entity's tint (command 15): the guest multiplies the colour by
	/// the tint's r, g and b, as the world material does; its a is the alpha, stated apart
	/// (command 14) and drawn as the piece's transparency.
	/// </summary>
	public static Color Tinted(Color stated, Vector4 tint) =>
		new(stated.R * Channel(tint.X), stated.G * Channel(tint.Y), stated.B * Channel(tint.Z), stated.A);

	private static float Channel(float value) => float.IsFinite(value) ? Math.Max(value, 0f) : 1f;

	/// <summary>The model a resource id names, through the props index and the shared loader, built
	/// off the main thread once; null until it stands.</summary>
	private Mesh? MeshOf(uint hash)
	{
		if (_meshes.TryGetValue(hash, out Mesh? mesh))
		{
			return mesh;
		}
		if (_loading.Contains(hash))
		{
			return null;
		}
		if (Refii.Level.Engine_PropModelIndex.Resolve(hash, Array.Empty<string>()) is not string path)
		{
			_meshes[hash] = null;
			if (_reported.Add(hash))
			{
				GD.Print($"[map-table] model {hash:X8}: the props index names no model for it");
			}
			return null;
		}
		_loading.Add(hash);
		System.Threading.Tasks.Task.Run(() =>
		{
			Mesh? loaded = null;
			try
			{
				loaded = ResourceLoader.Load<Mesh>(Engine_BnkMeshLoader.PathPrefix + path, "Mesh");
			}
			catch (Exception)
			{
				loaded = null;
			}
			_loaded.Enqueue((hash, loaded is not null && loaded.GetSurfaceCount() > 0 ? loaded : null));
		});
		return null;
	}

	private static Vector3 ToGodot(Vector3 guest) => Refii.Core.Engine_GuestCoords.GuestToGodot(guest);
}
