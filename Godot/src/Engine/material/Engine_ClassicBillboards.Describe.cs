using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;

namespace Refii.Models;

/// <summary>The debug channel's read of the far trees: what the cards are drawn from, and what they draw.</summary>
public partial class Engine_ClassicBillboards
{
    /// <summary>The state a kind was captured under when it came into range.</summary>
    private sealed record Moment(double Seconds, string Level, Vector3 SunColour, Vector3 SunDirection,
        float Brightness, Vector4 FrameAmbient, Vector4 CaptureAmbient);

    /// <summary>The cards drawn once more, alone, into a picture of their own that can be read back.</summary>
    private sealed record Probe(string Name, SubViewport Viewport, ulong Frame);

    /// <summary>
    /// What each probe draws: the cards on the material on screen (its uniform set and all), on a
    /// fresh copy of it, and then one term of the stage at a time on fresh copies.
    /// </summary>
    private static readonly (string Name, string? Show)[] ProbeKinds =
    {
        ("onScreenMaterial", null),
        ("freshMaterial", string.Empty),
        ("picture", " (c).rgb = textureLod(ps_g_DiffuseTextureSampler, v_texcoord1.xy, 0.0).rgb;"),
        ("extinction", " (c).rgb = v_texcoord2.rgb;"),
        ("haze", " (c).rgb = v_texcoord3.rgb;"),
        ("exposure, c31.x, c12.w", " (c).rgb = vec3(xr_const(xr_ps_constants, 20).w, xr_const(xr_ps_constants, 31).x, xr_const(xr_ps_constants, 12).w);"),
    };

    private const int ProbeWidth = 480, ProbeHeight = 270;

    private readonly List<Probe> _probes = new();

    private static Moment Now(Kind kind)
    {
        Engine_ClassicFeed.TrySun(out Vector3 colour, out Vector3 direction, out _);
        float[] c20 = Engine_ClassicConstants.ReadFrame(true, Engine_ClassicRegisters.Ps.GlobalAmbientAndBrightness, 1);
        return new Moment(Time.GetTicksMsec() / 1000.0,
            Refii.Host.HostBridge.GetCurrentLevel() is { } level ? level.World + "/" + level.Level : string.Empty,
            colour, direction, Brightness, new Vector4(c20[0], c20[1], c20[2], c20[3]), kind.CaptureAmbient);
    }

    private static Dictionary<string, object?>? Tell(Moment? moment) => moment is null ? null : new()
    {
        ["seconds"] = moment.Seconds,
        ["level"] = moment.Level,
        ["sunColour"] = Three(moment.SunColour),
        ["sunDirection"] = Three(moment.SunDirection),
        ["brightness"] = moment.Brightness,
        ["ps c20"] = Lanes(moment.FrameAmbient),
        ["captureAmbient"] = Lanes(moment.CaptureAmbient),
    };

    private static double[] Three(Vector3 v) => new double[] { v.X, v.Y, v.Z };

    private static double[] Lanes(Vector4 v) => new double[] { v.X, v.Y, v.Z, v.W };

    /// <summary>
    /// What the far trees are drawn from, for the debug channel: each kind's sphere, range, capture
    /// ambient, own registers and capture history, the textures the cards' material names, and the
    /// haze tables, constants and atlas read back from the graphics card.
    /// <paramref name="picture"/>: a path (.exr, linear) the mipped atlas is saved to; the capture
    /// before its mips goes beside it as <c>-source</c>, the probes' pictures as <c>-probe0</c> on.
    /// The first call also draws the probes (<see cref="ProbeKinds"/>), which a call some frames
    /// later reads. Reads the graphics card back, so only when asked. Main thread.
    /// </summary>
    public Dictionary<string, object?> Describe(string? picture)
    {
        double[][]? Table(StringName sampler)
        {
            using Image? image = (_cards?.GetShaderParameter(sampler).AsGodotObject() as Texture2D)?.GetImage();
            if (image is null || image.IsEmpty())
            {
                return null;
            }
            var texels = new double[9][];
            for (int i = 0; i < texels.Length; i++)
            {
                Color c = image.GetPixel(i * (image.GetWidth() - 1) / (texels.Length - 1), 0);
                texels[i] = new double[] { c.R, c.G, c.B };
            }
            return texels;
        }

        Atlas? atlas = _atlases[0];
        bool drawn = atlas is not null && atlas.Mips.Texture.TextureRdRid.IsValid;
        using Image? mipped = drawn ? atlas!.Mips.ReadTop() : null;
        using Image? source = drawn ? atlas!.Viewport.GetTexture().GetImage() : null;
        string? saved = drawn ? Save(mipped, picture) : null;
        string? savedSource = drawn ? Save(source, Beside(picture, "-source")) : null;
        float[]? mippedTexels = Texels(mipped), sourceTexels = Texels(source);
        using Image? psRows = Engine_ClassicConstants.ReadUploaded(true);
        using Image? vsRows = Engine_ClassicConstants.ReadUploaded(false);

        var ps = new float[Engine_ClassicConstants.Floats];
        var vs = new float[Engine_ClassicConstants.Floats];
        var kinds = new List<Dictionary<string, object?>>();
        foreach (Kind kind in _kinds.Values)
        {
            Engine_ClassicConstants.CopyRow(true, kind.Row, ps);
            Engine_ClassicConstants.CopyRow(false, kind.Row, vs);
            int stated = 0;
            foreach (GeometryInstance3D placement in kind.Sources)
            {
                stated += GodotObject.IsInstanceValid(placement) && Engine_ClassicTransfer.TreeAmbientOf(placement, out _) ? 1 : 0;
            }
            kinds.Add(new Dictionary<string, object?>
            {
                ["model"] = kind.Model,
                ["drawn"] = kind.Draw?.Visible ?? false,
                ["cell"] = kind.CellIndex,
                ["row"] = kind.Row,
                ["sphere"] = Lanes(kind.Sphere),
                ["fullUntil"] = kind.F,
                ["cull"] = kind.Cull,
                ["cards"] = kind.Placements,
                ["sources"] = kind.Sources.Count,
                ["sourcesWithAmbient"] = stated,
                ["captureAmbient"] = Lanes(kind.CaptureAmbient),
                ["ps c20"] = Four(ps, 20),
                ["ps c29"] = Four(ps, 29),
                ["ps c31"] = Four(ps, 31),
                ["vs c110"] = Four(vs, 110),
                ["vs c111"] = Four(vs, 111),
                ["vs c113"] = Four(vs, 113),
                ["uploaded ps c20"] = Uploaded(psRows, kind.Row, 20),
                ["uploaded ps c31"] = Uploaded(psRows, kind.Row, 31),
                ["uploaded vs c111"] = Uploaded(vsRows, kind.Row, 111),
                ["uploaded vs c113"] = Uploaded(vsRows, kind.Row, 113),
                ["captures"] = kind.Captures,
                ["firstCaptured"] = Tell(kind.First),
                ["capturedSince"] = Tell(kind.Since),
                ["meanBeforeMips"] = CellMean(sourceTexels, source, kind.CellIndex),
                ["meanAfterMips"] = CellMean(mippedTexels, mipped, kind.CellIndex),
            });
        }

        var bound = new Dictionary<string, object?>();
        foreach (StringName sampler in new[] { PsDiffuseTextureSamplerName, VsS16Name, VsS17Name })
        {
            bound[sampler.ToString()] = Bound(_cards?.GetShaderParameter(sampler).AsGodotObject() as Texture2D);
        }
        return new Dictionary<string, object?>
        {
            ["seconds"] = Time.GetTicksMsec() / 1000.0,
            ["brightness"] = Brightness,
            ["eye"] = _cards?.GetShaderParameter(VsCameraPosName).AsVector4() is { } eye ? new double[] { eye.X, eye.Y, eye.Z } : null,
            ["extinction"] = Table(VsS16Name),
            ["inScattering"] = Table(VsS17Name),
            ["picture"] = saved,
            ["pictureBeforeMips"] = savedSource,
            ["atlasSize"] = atlas is null ? null : new[] { atlas.Viewport.Size.X, atlas.Viewport.Size.Y },
            ["mipRenders"] = atlas?.Mips.Counts.Renders,
            ["mipTargets"] = atlas?.Mips.Counts.Targets,
            ["captureRow"] = atlas?.Row,
            ["uploaded capture ps c20"] = Uploaded(psRows, atlas?.Row ?? -1, 20),
            ["constantRows"] = psRows?.GetHeight(),
            ["bound"] = bound,
            ["probes"] = drawn ? Probes(picture) : null,
            ["kinds"] = kinds,
        };
    }

    private static double[] Four(float[] row, int register) =>
        new double[] { row[register * 4], row[register * 4 + 1], row[register * 4 + 2], row[register * 4 + 3] };

    /// <summary>A register as the graphics card holds it; null when the row is not uploaded.</summary>
    private static double[]? Uploaded(Image? rows, int row, int register)
    {
        if (rows is null || row < 0 || row >= rows.GetHeight())
        {
            return null;
        }
        Color c = rows.GetPixel(register, row);
        return new double[] { c.R, c.G, c.B, c.A };
    }

    private static string? Beside(string? path, string suffix) =>
        path is null ? null : path.EndsWith(".exr", StringComparison.OrdinalIgnoreCase) ? path[..^4] + suffix + ".exr" : path + suffix + ".exr";

    private static string? Save(Image? image, string? path) => path is null ? null
        : image is null || image.IsEmpty() ? "nothing captured" : image.SaveExr(path) + " " + path;

    private static Dictionary<string, object?>? Bound(Texture2D? texture)
    {
        if (texture is null)
        {
            return null;
        }
        Rid rid = texture.GetRid();
        Rid device = RenderingServer.TextureGetRdTexture(rid);
        return new Dictionary<string, object?>
        {
            ["type"] = texture.GetType().Name,
            ["texture"] = rid.Id,
            ["deviceTexture"] = device.Id,
            ["names"] = texture is Texture2Drd own ? own.TextureRdRid.Id : null,
            ["size"] = new[] { texture.GetWidth(), texture.GetHeight() },
        };
    }

    /// <summary>The top mip as RGBA floats.</summary>
    private static float[]? Texels(Image? image)
    {
        if (image is null || image.IsEmpty())
        {
            return null;
        }
        using var top = (Image)image.Duplicate();
        top.ClearMipmaps();
        top.Convert(Image.Format.Rgbaf);
        return MemoryMarshal.Cast<byte, float>(top.GetData()).ToArray();
    }

    /// <summary>{r, g, b, share} over the covered texels of an atlas cell.</summary>
    private static double[]? CellMean(float[]? texels, Image? image, int cell) => texels is null || cell < 0
        ? null
        : CoveredMean(texels, image!.GetWidth(), new Rect2I(cell % Columns * Cell, cell / Columns * Cell, Cell, Cell));

    /// <summary>The mean colour of the texels of <paramref name="area"/> whose alpha passes the cards' cut, and their share of it.</summary>
    internal static double[] CoveredMean(ReadOnlySpan<float> texels, int width, Rect2I area)
    {
        double r = 0, g = 0, b = 0;
        long covered = 0;
        for (int y = area.Position.Y; y < area.End.Y; y++)
        {
            for (int x = area.Position.X; x < area.End.X; x++)
            {
                int at = (y * width + x) * 4;
                if (at + 3 >= texels.Length || texels[at + 3] < AlphaThreshold)
                {
                    continue;
                }
                r += texels[at];
                g += texels[at + 1];
                b += texels[at + 2];
                covered++;
            }
        }
        double n = Math.Max(covered, 1);
        return new[] { r / n, g / n, b / n, covered / (double)Math.Max((long)area.Size.X * area.Size.Y, 1L) };
    }

    /// <summary>Reads the probes the last call drew; draws new ones when there are none.</summary>
    private object Probes(string? picture)
    {
        if (_probes.Count == 0)
        {
            Camera3D? camera = Engine_ClassicViews.Camera(0) ?? GetViewport()?.GetCamera3D();
            if (camera is null || _cards is null)
            {
                return "no camera";
            }
            foreach ((string name, string? show) in ProbeKinds)
            {
                DrawProbe(name, show, camera);
            }
            return "drawing: ask again in half a second";
        }
        if (Engine.GetProcessFrames() < _probes[0].Frame + 15)
        {
            return "drawing: ask again";
        }
        var told = new Dictionary<string, object?>();
        for (int i = 0; i < _probes.Count; i++)
        {
            Probe probe = _probes[i];
            using Image? image = probe.Viewport.GetTexture().GetImage();
            told[probe.Name] = new Dictionary<string, object?>
            {
                ["mean"] = Texels(image) is { } texels ? CoveredMean(texels, image!.GetWidth(), new Rect2I(Vector2I.Zero, image.GetSize())) : null,
                ["saved"] = Save(image, Beside(picture, "-probe" + i)),
            };
            probe.Viewport.QueueFree();
        }
        _probes.Clear();
        return told;
    }

    /// <summary>
    /// The visible cards in a world of their own, seen by a copy of the view's camera: linear, no
    /// tonemap, nothing else drawn. Their stage takes its place on screen from the kinds' rows, so
    /// it draws there what it draws in the scene.
    /// </summary>
    private void DrawProbe(string name, string? show, Camera3D view)
    {
        ShaderMaterial material = _cards!;
        if (show is not null)
        {
            if (CardShader(show) is not { } shader)
            {
                return;
            }
            // A new material on the same textures: its uniform set is built from what they are now.
            material = CardMaterial();
            material.Shader = shader;
            material.SetShaderParameter(VsCameraPosName, _cards!.GetShaderParameter(VsCameraPosName));
            material.SetShaderParameter(VsCameraZVectorName, _cards.GetShaderParameter(VsCameraZVectorName));
        }
        var viewport = new SubViewport
        {
            Name = "BillboardProbe",
            OwnWorld3D = true,
            TransparentBg = true,
            UseHdr2D = true,
            Msaa3D = Viewport.Msaa.Disabled,
            Size = new Vector2I(ProbeWidth, ProbeHeight),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        var camera = new Camera3D
        {
            Fov = view.Fov,
            KeepAspect = view.KeepAspect,
            Near = view.Near,
            Far = view.Far,
            CullMask = view.CullMask,
            Current = true,
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0f, 0f, 0f, 0f),
                TonemapMode = Godot.Environment.ToneMapper.Linear,
            },
        };
        viewport.AddChild(camera);
        AddChild(viewport);
        camera.GlobalTransform = view.GlobalTransform;
        foreach (Kind kind in _visible)
        {
            var draw = new MeshInstance3D
            {
                Mesh = kind.Draw!.Mesh,
                MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Layers = kind.Draw.Layers,
                TopLevel = true,
            };
            viewport.AddChild(draw);
            draw.SetInstanceShaderParameter(RowUniform, kind.Row);
            draw.SetInstanceShaderParameter(CullUniform, kind.Cull);
        }
        _probes.Add(new Probe(name, viewport, Engine.GetProcessFrames()));
    }
}
