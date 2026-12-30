using System;
using System.Threading.Tasks;
using Godot;

namespace Refii.Models;

/// <summary>
/// Fable 3's dust storm: four planes of one dust texture ahead of the eye, blended into the scene by
/// the final composite (its DUSTSTORM variants, Engine_ClassicPostFable3). This works the planes out
/// once a frame and view; the composite only reads them.
/// </summary>
/// <remarks>
/// THE SWITCH (`sub_82C83828`): the theme's Dust Alpha is not zero; DUSTSTORM_MODE is its Dust
/// Multiply (`sub_82C85830`, 0x82C85AA0). The title also asks for a byte of its post object that no
/// frame function writes (P+1); it is taken as set, which is not proven.
///
/// THE PLANES (`sub_82CE3D28`, `sub_82CE3898`): each keeps a place in view space (x right, y up, z
/// ahead), starting 0, 15, 30 and 45 ahead. A frame moves it by the wind, by the camera's own step
/// backwards, and by the turn of the last forward vector, all in the view's axes, and wraps it to
/// 35 x 35 x 60 (`sub_82CE36D0`). It fades in over its nearest 8 and out over its last 13. The
/// texture's scale is the size a 17.5 half-width has on the screen at that distance. The colour is
/// the dust's through the fog between eye and plane (`sub_82C7A968`), times Dust Brightness. It
/// is drawn with a wrapping, smooth fetch (`sub_82CE34A8`).
///
/// The planes stand still while there is no dust, as the title's: it runs none of this then.
/// </remarks>
public static class Engine_ClassicDust
{
    public const int Planes = 4;
    /// <summary>g_DustPlanes' floats: two registers a plane.</summary>
    public const int PlaneFloats = Planes * 8;
    private const float Across = 35f, Deep = 60f, HalfWidth = 17.5f, FadeIn = 8f, FadeOut = 13f;

    /// <summary>A view's planes as the composite binds them.</summary>
    public sealed class Frame
    {
        /// <summary>g_DustPlanes, g_DustPlanesZ, g_DustPlanesAlpha.</summary>
        public readonly float[] Rows = new float[PlaneFloats], Z = new float[Planes], Alpha = new float[Planes];
        /// <summary>DUSTSTORM_MODE: the dust multiplies the scene.</summary>
        public bool Multiply;
        /// <summary>The dust texture; empty while there is no dust.</summary>
        public Rid Texture;

        internal void CopyTo(Frame other)
        {
            Rows.CopyTo(other.Rows, 0);
            Z.CopyTo(other.Z, 0);
            Alpha.CopyTo(other.Alpha, 0);
            other.Multiply = Multiply;
            other.Texture = Texture;
        }
    }

    /// <summary>What a view's planes carry from frame to frame.</summary>
    internal sealed class State
    {
        public readonly Vector3[] At = { new(0f, 0f, 0f), new(0f, 0f, 15f), new(0f, 0f, 30f), new(0f, 0f, 45f) };
        public Vector3 Eye, Forward;
        public float Seconds;
        public bool Started;
        public readonly Frame Next = new(), Published = new();
    }

    private static readonly object Gate = new();
    private static readonly State[] _states = { new(), new() };
    private static uint _hash;
    private static Task<Texture2D?>? _loading;
    private static Texture2D? _texture;

    /// <summary>The view's planes into <paramref name="into"/>; false while there is no dust. Any thread.</summary>
    public static bool TryTake(int view, Frame into)
    {
        lock (Gate)
        {
            Frame frame = _states[Math.Clamp(view, 0, _states.Length - 1)].Published;
            if (!frame.Texture.IsValid)
            {
                return false;
            }
            frame.CopyTo(into);
            return true;
        }
    }

    /// <summary>Main thread, once a frame, after the theme and the atmosphere's registers and tables.</summary>
    public static void Pump(Camera3D? camera)
    {
        float alpha = Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.DustAlpha);
        Rid texture = Engine_ClassicThemeFable3.Live && alpha != 0f ? Texture(Engine_ClassicThemeFable3.DustTexture) : default;
        int views = Engine_ClassicViews.Count;
        for (int v = 0; v < _states.Length; v++)
        {
            State state = _states[v];
            Camera3D? view = v >= views ? null : views == 1 ? camera : Engine_ClassicViews.Camera(v) ?? camera;
            if (texture.IsValid && view is not null)
            {
                Step(state, view, v);
                state.Next.Texture = texture;
            }
            else
            {
                state.Next.Texture = default;
            }
            lock (Gate)
            {
                state.Next.CopyTo(state.Published);
            }
        }
    }

    private static void Step(State state, Camera3D camera, int view)
    {
        Transform3D at = camera.GlobalTransform.Orthonormalized();
        Vector3 forward = -at.Basis.Z;
        float seconds = Engine_ClassicFeed.Seconds;
        if (!state.Started)
        {
            state.Started = true;
            (state.Eye, state.Forward, state.Seconds) = (at.Origin, forward, seconds);
        }
        // The wind is (direction x speed) in the guest's axes.
        Vector3 wind = Refii.Core.Engine_GuestCoords.GuestToGodot(new Vector3(
            Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.DustWindDirection),
            Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.DustWindDirection + 4),
            Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.DustWindDirection + 8))) *
            Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.DustWindSpeed);
        Vector3 step = InView(at.Basis, wind) * (seconds - state.Seconds) - InView(at.Basis, at.Origin - state.Eye);
        Vector3 turned = InView(at.Basis, state.Forward);
        (state.Eye, state.Forward, state.Seconds) = (at.Origin, forward, seconds);

        // c64..c68 as the pass reads them back: the sun, the ranges, the near fog.
        Span<float> fog = stackalloc float[20];
        Engine_ClassicConstants.ReadFrameView(view, true, Engine_ClassicRegisters.Ps.AtmosphereBetaRayleigh, fog);
        Vector3 ahead = Refii.Core.Engine_GuestCoords.GodotToGuest(forward);
        Projection projection = camera.GetCameraProjection();
        var scale = new Vector2(MathF.Abs(projection.X.X), MathF.Abs(projection.Y.Y));

        Frame frame = state.Next;
        float dust = Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.DustAlpha);
        float brightness = Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.DustBrightness);
        var colour = new Vector3(
            Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.DustColour),
            Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.DustColour + 4),
            Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.DustColour + 8));
        frame.Multiply = Engine_ClassicThemeFable3.Param(Engine_ClassicThemeFable3.DustMultiply) != 0f;
        for (int i = 0; i < Planes; i++)
        {
            state.At[i] = Move(state.At[i], step, turned);
            (Vector3 inScatter, Vector3 extinction) = Fog(fog, ahead, state.At[i].Z);
            Vector3 lit = (inScatter + (colour - inScatter) * extinction) * brightness;
            Write(frame, i, state.At[i], scale, dust, lit);
        }
    }

    /// <summary>A world vector in the view's axes: x right, y up, z ahead.</summary>
    internal static Vector3 InView(Basis camera, Vector3 world) =>
        new(world.Dot(camera.X), world.Dot(camera.Y), -world.Dot(camera.Z));

    /// <summary>One frame of a plane: the step, then the turn at its new distance, then the wrap.</summary>
    internal static Vector3 Move(Vector3 at, Vector3 step, Vector3 turned)
    {
        at += step;
        // A turn of a quarter or more has no place on the plane ahead; the title divides regardless.
        if (turned.Z > 1e-4f)
        {
            at.X += turned.X / turned.Z * at.Z;
            at.Y += turned.Y / turned.Z * at.Z;
        }
        return new Vector3(Wrap(at.X, Across), Wrap(at.Y, Across), Wrap(at.Z, Deep));
    }

    /// <summary>One plane's registers: the texture's scale and place, the colour times its alpha, the distance.</summary>
    internal static void Write(Frame frame, int plane, Vector3 at, Vector2 projection, float dust, Vector3 colour)
    {
        float fade = at.Z < FadeIn ? at.Z / FadeIn : at.Z > Deep - FadeOut ? (Deep - at.Z) / FadeOut : 1f;
        float alpha = dust * fade;
        int o = plane * 8;
        frame.Rows[o] = at.Z / (HalfWidth * projection.X);
        frame.Rows[o + 1] = at.Z / (HalfWidth * projection.Y);
        frame.Rows[o + 2] = 0.5f - at.X / Across;
        frame.Rows[o + 3] = 0.5f + at.Y / Across;
        frame.Rows[o + 4] = colour.X * alpha;
        frame.Rows[o + 5] = colour.Y * alpha;
        frame.Rows[o + 6] = colour.Z * alpha;
        frame.Rows[o + 7] = alpha;
        frame.Z[plane] = at.Z;
        frame.Alpha[plane] = alpha;
    }

    /// <summary>
    /// `sub_82C7A968`: the light the fog adds and the share it lets through between the eye and a point
    /// <paramref name="distance"/> along <paramref name="direction"/>; both one before the fog starts.
    /// <paramref name="fog"/> holds c64..c68.
    /// </summary>
    internal static (Vector3 InScatter, Vector3 Extinction) Fog(ReadOnlySpan<float> fog, Vector3 direction, float distance)
    {
        float into = distance - fog[12];
        if (into <= 0f)
        {
            return (Vector3.One, Vector3.One);
        }
        float cosine = -(fog[8] * direction.X + fog[9] * direction.Y + fog[10] * direction.Z);
        var close = new Vector3(fog[16], fog[17], fog[18]);
        Vector3 sky = Engine_ClassicAtmosphere.InScatteringAt(cosine);
        return (close + (sky - close) * Math.Clamp(into * fog[14], 0f, 1f), Engine_ClassicAtmosphere.ExtinctionAt(into * fog[15]));
    }

    private static float Wrap(float value, float size)
    {
        float left = value % size;
        return !float.IsFinite(left) ? 0f : left < 0f ? left + size : left;
    }

    /// <summary>The theme's dust texture, decoded off the main thread; empty until it stands.</summary>
    private static Rid Texture(uint hash)
    {
        if (hash != _hash)
        {
            _hash = hash;
            _texture = null;
            _loading = hash == 0u ? null : Task.Run(() => Decode(hash));
        }
        if (_loading is { IsCompleted: true } done)
        {
            _loading = null;
            _texture = done.Result;
            if (_texture is null)
            {
                GD.Print($"[postfx] the dust texture 0x{hash:X8} did not load");
            }
        }
        return _texture?.GetRid() ?? default;
    }

    private static Texture2D? Decode(uint hash)
    {
        try
        {
            return Refii.Level.Engine_EnvironmentTextures.Load(hash, Engine_BnkMeshLoader.ReadBytes, out _);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
