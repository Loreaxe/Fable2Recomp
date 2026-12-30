using System;
using System.Collections.Generic;
using Godot;
using Refii.Level;

namespace Refii.Lighting;

/// <summary>
/// The baked light and occlusion Fable 3's repeated plants take from the ground they stand on.
/// </summary>
/// <remarks>
/// The title's repeated vertex stages read the landscape's own two bake textures (s16 the intensity
/// and occlusion, s17 the colour) at the vertex's place on the heightfield: the light is the colour
/// times (blue x 31 + red) x 2 x the flicker, the occlusion the green raised to the theme's
/// contrast. A scatter batch here can span landscapes and its material is shared by every level, so
/// the two reads are made once per copy at its origin and ride the copy's instance colour: rgb the
/// colour times (blue x 31 + red), a the green. The stage applies the rest as the title does.
/// Unbound, both read zero: no ground light, and an occlusion that took the ambient off as well.
/// </remarks>
public sealed class Engine_ClassicGroundBake
{
    private readonly record struct Page(byte[] Texels, int Width, int Height)
    {
        /// <summary>Bilinear, clamped, as the title samples it; 0..1 per channel.</summary>
        public Vector3 At(float u, float v)
        {
            float x = Math.Clamp((u * Width) - 0.5f, 0f, Width - 1);
            float y = Math.Clamp((v * Height) - 0.5f, 0f, Height - 1);
            int x0 = (int)x, y0 = (int)y;
            int x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
            Vector3 top = Texel(x0, y0).Lerp(Texel(x1, y0), x - x0);
            Vector3 bottom = Texel(x0, y1).Lerp(Texel(x1, y1), x - x0);
            return top.Lerp(bottom, y - y0);
        }

        private Vector3 Texel(int x, int y)
        {
            int at = ((y * Width) + x) * 4;
            return new Vector3(Texels[at], Texels[at + 1], Texels[at + 2]) / 255f;
        }
    }

    private readonly record struct Landscape(
        float OriginX, float OriginZ, float SpanX, float SpanZ, Vector4 Factor, Page Colour, Page? Intensity);

    private readonly List<Landscape> _landscapes = new();

    public int Count => _landscapes.Count;

    /// <summary>Adds one landscape's pair; false when the grid or the colour does not decode.</summary>
    public bool Add(GhfHeights grid, byte[] colourBlob, byte[] intensityBlob)
    {
        if (colourBlob.Length == 0 || Decode(colourBlob) is not { } colour)
        {
            return false;
        }
        Page? intensity = intensityBlob.Length > 0 ? Decode(intensityBlob) : null;
        return Add(grid, colour, intensity);
    }

    /// <summary>The same from pages already decoded to RGBA8.</summary>
    internal bool Add(GhfHeights grid, (byte[] Texels, int Width, int Height) colour, (byte[] Texels, int Width, int Height)? intensity) =>
        Add(grid, new Page(colour.Texels, colour.Width, colour.Height),
            intensity is { } i ? new Page(i.Texels, i.Width, i.Height) : null);

    private bool Add(GhfHeights grid, Page colour, Page? intensity)
    {
        Vector4 factor = Engine_LevelBakedLighting.Fable3LightmapUvFactor(grid.Width, grid.Height, grid.Spacing);
        if (factor.X <= 0f || factor.Y <= 0f)
        {
            return false;
        }
        _landscapes.Add(new Landscape(
            grid.OriginX, grid.OriginZ, (grid.Width - 1) * grid.Spacing, (grid.Height - 1) * grid.Spacing,
            factor, colour, intensity));
        return true;
    }

    /// <summary>
    /// The instance colour of a copy at (x, z), region space before the root's mirror: the first
    /// landscape covering the point answers. False where none does.
    /// </summary>
    public bool TrySample(float x, float z, out Color bake)
    {
        foreach (Landscape landscape in _landscapes)
        {
            float dx = x - landscape.OriginX, dz = z - landscape.OriginZ;
            if (dx < 0f || dz < 0f || dx > landscape.SpanX || dz > landscape.SpanZ)
            {
                continue;
            }
            float u = (dx * landscape.Factor.X) + landscape.Factor.Z;
            float v = (dz * landscape.Factor.Y) + landscape.Factor.W;
            Vector3 colour = landscape.Colour.At(u, v);
            // An entry with no intensity texture binds white, as the ground's own stages do.
            Vector3 intensity = landscape.Intensity?.At(u, v) ?? Vector3.One;
            Vector3 light = colour * ((intensity.Z * 31f) + intensity.X);
            bake = new Color(light.X, light.Y, light.Z, intensity.Y);
            return true;
        }
        bake = default;
        return false;
    }

    /// <summary>
    /// Writes the bake over a scatter batch's instance colours (the slot's last four floats). A copy
    /// off every landscape keeps the colour it has. True when any was written.
    /// </summary>
    public bool Apply(float[] buffer, int stride, IReadOnlyList<Transform3D> instances)
    {
        bool any = false;
        for (int i = 0; i < instances.Count; i++)
        {
            Vector3 origin = instances[i].Origin;
            if (!TrySample(origin.X, origin.Z, out Color bake))
            {
                continue;
            }
            int at = (i * stride) + stride - 4;
            buffer[at] = bake.R;
            buffer[at + 1] = bake.G;
            buffer[at + 2] = bake.B;
            buffer[at + 3] = bake.A;
            any = true;
        }
        return any;
    }

    private static Page? Decode(byte[] blob)
    {
        try
        {
            using Image? image = Refii.Textures.Engine_TexImage.TryCreateImage(blob, out _);
            if (image is null)
            {
                return null;
            }
            if (image.IsCompressed())
            {
                image.Decompress();
            }
            image.ClearMipmaps();
            image.Convert(Image.Format.Rgba8);
            return new Page(image.GetData(), image.GetWidth(), image.GetHeight());
        }
        catch (Exception)
        {
            return null;
        }
    }
}
