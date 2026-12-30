using System;
using Godot;
using Godot.Collections;
using Refii.Core;

namespace Refii.Models;

/// <summary>
/// Fable 3's screen shadow mask (classic_screen_shadow_fable3.glsl): the sun's shadow and, in two
/// channels of their own, every shadowing spot's.
/// </summary>
/// <remarks>
/// THE TITLE'S PASS (disc addresses). `sub_821C2738` takes a target of half the frame's width and
/// height, four 8-bit channels. `sub_8225A108` then draws the sun into it when there is a caster
/// (`sub_82289EC0`, all four channels) or clears it to white, and `sub_8218E8D8` goes over the scene's
/// shadowing spots: it renders each one's map and draws it over the whole target (`sub_82CBF328`:
/// blue and alpha, source and destination one, the smaller kept). Both draws go through
/// `sub_8225EA48`, which states a disk radius of 2.5 / map size. `sub_82186298` binds the result at
/// s8, linear and clamped.
///
/// A material reads x and z on an opaque draw and y and w on a transparent one (g_IsTransparent), x or y
/// for a slot with its ScreenSpaceShadowMask and z or w for one with its SpotLightShadowMask.
///
/// KNOWN GAP: y and w are the title's fractions on the nearest TRANSPARENT surface, from a depth of
/// those surfaces alone (`sub_82257988`). The host draws no such depth, so they hold what the title
/// writes where there is none: the sun's fraction on the surface behind, and no spot shadow.
/// At most <see cref="Engine_ClassicSpotShadows.MaxMaps"/> spots shadow at once.
/// </remarks>
public partial class Engine_ClassicScreenShadow
{
    public const string Fable3ShaderPath = "res://src/Engine/material/classic_screen_shadow_fable3.glsl";

    /// <summary>The block's floats: Fable 2's head, the counts, then a spot's rows, position, direction and map.</summary>
    private const int Fable3HeadFloats = ParamsBytes / 4 + 4, Fable3SpotFloats = 16 + 3 * 4;
    private const int Fable3ParamsBytes = (Fable3HeadFloats + Engine_ClassicSpotShadows.MaxMaps * Fable3SpotFloats) * 4;

    /// <summary>Taken at construction: the effects are built with the level's lighting, after the title is known.</summary>
    private readonly bool _fable3 = Engine_ClassicTokensFable3.Active;
    private readonly Refii.Core.Engine_UniformSetKey _setFable3 = new(7);
    private Rid _noMaps;
    private readonly byte[] _bytesFable3 = new byte[Fable3ParamsBytes];
    private readonly float[] _spotFloats = new float[Fable3ParamsBytes / 4];

    private const string MaskSampler = "uniform sampler2D ps_g_ScreenShadowMap : hint_default_black, ";

    /// <summary>
    /// A stage that reads the mask, with the sampler Fable 3 sets for it: linear, since the mask is
    /// half the frame's size. The translated declaration is point sampled, as Fable 2's full-size mask is.
    /// </summary>
    internal static string AdaptFable3Stage(string pixel) => Engine_ClassicTokensFable3.Active
        ? pixel.Replace(MaskSampler + "filter_nearest", MaskSampler + "filter_linear", StringComparison.Ordinal)
        : pixel;

    /// <summary>Half the frame (`sub_821C2738` 0x821C2814, 0x821C2820), at least one texel.</summary>
    internal static Vector2I MaskSize(Vector2I frame) => new(Math.Max(1, frame.X / 2), Math.Max(1, frame.Y / 2));

    /// <summary>
    /// The block's end as the shader reads it: the mask's size and the maps' texels, the frame's
    /// size with the sun and spot counts, then the spots. <paramref name="at"/> is where the head stops.
    /// </summary>
    internal static void PackFable3(Span<float> block, int at, Vector2I frame, Engine_ClassicSpotShadows.MaskFrame mask, bool sun)
    {
        Vector2I size = MaskSize(frame);
        int spots = Math.Min(mask.Spots.Length, Engine_ClassicSpotShadows.MaxMaps);
        ReadOnlySpan<float> tail = stackalloc float[8]
        {
            size.X, size.Y, 1f / Engine_ClassicShadows.MapSize, 1f / Engine_ClassicSpotShadows.MapSize,
            frame.X, frame.Y, sun && mask.Sun ? 1f : 0f, spots,
        };
        tail.CopyTo(block.Slice(at, 8));
        at += 8;
        for (int k = 0; k < spots; k++, at += Fable3SpotFloats)
        {
            Engine_ClassicSpotShadows.MaskSpot spot = mask.Spots[k];
            spot.Rows.AsSpan(0, 16).CopyTo(block.Slice(at, 16));
            ReadOnlySpan<float> rest = stackalloc float[12]
            {
                spot.Position.X, spot.Position.Y, spot.Position.Z, spot.Range,
                spot.Direction.X, spot.Direction.Y, spot.Direction.Z, spot.Cos,
                spot.Layer, 0f, 0f, 0f,
            };
            rest.CopyTo(block.Slice(at + 16, 12));
        }
    }

    /// <summary>Render thread: the array bound while there are no spot maps, one empty texel.</summary>
    private bool InitialiseFable3()
    {
        _noMaps = _rd!.TextureCreate(new RDTextureFormat
        {
            Width = 1, Height = 1, ArrayLayers = 1, Format = RenderingDevice.DataFormat.R32Sfloat,
            TextureType = RenderingDevice.TextureType.Type2DArray,
            UsageBits = RenderingDevice.TextureUsageBits.SamplingBit,
        }, new RDTextureView(), new Array<byte[]> { new byte[4] });
        return _noMaps.IsValid;
    }

    private void ReleaseFable3(RenderingDevice rd)
    {
        if (_noMaps.IsValid) rd.FreeRid(_noMaps);
        _noMaps = default;
    }

    private void RenderFable3(RenderSceneBuffersRD buffers, RenderSceneDataRD scene, Engine_ClassicShadows shadows)
    {
        Vector2I frame = buffers.GetInternalSize();
        if (frame.X <= 0 || frame.Y <= 0)
        {
            return;
        }
        EnsureTarget(frame);
        if (Refii.Core.Engine_RdHealth.IsDeviceLost || !_target.IsValid || !_whiteRid.IsValid)
        {
            return;
        }
        int view = Engine_ClassicViews.Count > 1 ? View : 0;
        if (Engine_ClassicViews.Count > 1)
        {
            shadows.CopyForView(_rd!, view);
        }
        Rid near = _whiteRid, far = _whiteRid;
        bool sun = false;
        if (shadows.CascadeTexture(0) is Texture2Drd c0 && shadows.CascadeTexture(1) is Texture2Drd c1 &&
            c0.TextureRdRid.IsValid && c1.TextureRdRid.IsValid)
        {
            (near, far, sun) = (c0.TextureRdRid, c1.TextureRdRid, true);
        }
        Rid maps = Engine_ClassicSpotShadows.Maps.TextureRdRid;
        Engine_ClassicSpotShadows.MaskFrame mask = Engine_ClassicSpotShadows.Frame;
        if (!maps.IsValid)
        {
            maps = _noMaps;
            mask = mask with { Spots = System.Array.Empty<Engine_ClassicSpotShadows.MaskSpot>() };
        }

        int at = WriteView(scene, view);
        _floats.AsSpan(0, at).CopyTo(_spotFloats);
        PackFable3(_spotFloats, at, frame, mask, sun);
        Buffer.BlockCopy(_spotFloats, 0, _bytesFable3, 0, Fable3ParamsBytes);
        _rd!.BufferUpdate(_params, 0, Fable3ParamsBytes, _bytesFable3);

        Rid depth = buffers.GetDepthLayer(0, false);
        Rid set = _setFable3.For(_rd, stackalloc Rid[] { depth, near, far, _target, _params, _rotation, maps });
        if (!set.IsValid)
        {
            var uniforms = new Array<RDUniform>();
            void Sampled(int binding, Rid texture)
            {
                var u = new RDUniform { UniformType = RenderingDevice.UniformType.SamplerWithTexture, Binding = binding };
                u.AddId(_nearest);
                u.AddId(texture);
                uniforms.Add(u);
            }
            Sampled(0, depth);
            Sampled(1, near);
            Sampled(2, far);
            var image = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = 3 };
            image.AddId(_target);
            uniforms.Add(image);
            var block = new RDUniform { UniformType = RenderingDevice.UniformType.UniformBuffer, Binding = 4 };
            block.AddId(_params);
            uniforms.Add(block);
            Sampled(5, _rotation);
            Sampled(6, maps);
            set = _setFable3.Hold(UniformSetCacheRD.GetCache(_shader, 0, uniforms));
            GC.KeepAlive(uniforms);
        }
        if (!Refii.Core.Engine_RdHealth.CheckRdValid(set, "Engine_ClassicScreenShadow.Fable3"))
        {
            return;
        }
        Vector2I size = MaskSize(frame);
        long list = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(list, _pipeline);
        _rd.ComputeListBindUniformSet(list, set, 0);
        _rd.ComputeListDispatch(list, (uint)((size.X + 7) / 8), (uint)((size.Y + 7) / 8), 1);
        _rd.ComputeListEnd();
    }
}
