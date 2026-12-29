using System;
using System.Buffers;
using System.Buffers.Binary;
using GdUnit4;
using Refii.Textures;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>A decode reads and writes pooled buffers: nothing a previous texture left in them may show.</summary>
[TestSuite]
public sealed class TexDecodePoolTests
{
    private const int HeaderBytes = 84;

    /// <summary>A Fable 2 header and one level: two planes of constant fill, or one with the other off.</summary>
    private static byte[] ConstantTexture(int width, int height, int codec, uint plane0, uint plane1)
    {
        var d = new byte[HeaderBytes + 48];
        void Put(int at, int value) => BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(at), value);
        Put(0x00, -2);
        Put(0x04, 48);
        Put(0x10, width);
        Put(0x14, height);
        Put(0x18, 39);
        Put(0x1C, 1);
        Put(0x20, HeaderBytes);
        Put(0x50, codec);
        Put(HeaderBytes, (int)plane0);
        Put(HeaderBytes + 4, 0x7F);
        Put(HeaderBytes + 12, (int)plane1);
        Put(HeaderBytes + 16, 0x7F);
        return d;
    }

    /// <summary>
    /// A Fable 3 alpha plane of 8x8 transparent blocks whose length Fable 2's fixed tables fill too: one
    /// run in the op table, and unused shade symbols from <paramref name="seed"/> to make up the size.
    /// </summary>
    private static byte[] ShortFable3Alpha(int seed)
    {
        const int Bytes = 196;
        var random = new Random(seed);
        var bits = new System.Collections.Generic.List<bool>();
        void Put(uint value, int count)
        {
            for (int i = 0; i < count; ++i)
            {
                bits.Add(((value >> i) & 1) != 0);
            }
        }

        Put(32, 16);
        Put(32, 16);
        Put(2, 4);
        Put(0, 8);
        Put(0, 64);
        Put(0, 32);
        // 512 shade symbols: zero is one bit, a scaled frequency ten.
        int scaled = ((Bytes * 8) - (44 + 96 + 512 + 37 + 6)) / 9;
        for (int i = 0; i < 512; ++i)
        {
            if (random.Next(512 - i) < scaled)
            {
                --scaled;
                Put(3, 2);
                Put((uint)random.Next(16), 4);
                Put((uint)random.Next(16), 4);
            }
            else
            {
                Put(0, 1);
            }
        }

        // The op table: symbol 6 alone, a transparent run of 64 and no extra.
        Put(0, 6);
        Put(1, 2);
        Put(1, 4);
        Put(0, 25);
        Put(0, 6);

        var body = new byte[Bytes];
        for (int i = 0; i < bits.Count; ++i)
        {
            if (bits[i])
            {
                // Big-endian words, each read from its low bit up.
                body[((i / 32) * 4) + 3 - ((i % 32) / 8)] |= (byte)(1 << (i % 8));
            }
        }

        return body;
    }

    /// <summary>
    /// A short plane can end cleanly as either game's: the running title's own layout is asked first.
    /// Fable 3's button shadow, a soft disc, came out as an opaque black square otherwise.
    /// </summary>
    [TestCase]
    public void AShortPlaneIsReadInTheRunningTitlesLayout()
    {
        Refii.Core.Engine_Title before = Refii.Core.Engine_Title.Active;
        try
        {
            int ambiguous = 0;
            for (int seed = 0; seed < 4000 && ambiguous < 3; ++seed)
            {
                byte[] body = ShortFable3Alpha(seed);
                AssertThat(Engine_LhTexCodec.TryDecodeVariant(
                    body, 0, body.Length, 2, 32, 32, Engine_LhTexCodec.TexScheme.Fable3, out byte[] right, out _)).IsTrue();
                AssertThat(right.AsSpan().IndexOfAnyExcept((byte)0)).IsEqual(-1);
                if (!Engine_LhTexCodec.TryDecodeVariant(
                        body, 0, body.Length, 2, 32, 32, Engine_LhTexCodec.TexScheme.Fable2, out byte[] wrong, out _) ||
                    wrong.AsSpan().SequenceEqual(right))
                {
                    continue;
                }

                ++ambiguous;
                Refii.Core.Engine_Title.Active = Refii.Core.Engine_Title.Fable3;
                AssertThat(Engine_LhTexCodec.TryDecodeVariant(body, 0, body.Length, 2, 32, 32, out byte[] own, out _)).IsTrue();
                AssertThat(own.AsSpan().SequenceEqual(right)).IsTrue();
                Refii.Core.Engine_Title.Active = Refii.Core.Engine_Title.Fable2;
                AssertThat(Engine_LhTexCodec.TryDecodeVariant(body, 0, body.Length, 2, 32, 32, out own, out _)).IsTrue();
                AssertThat(own.AsSpan().SequenceEqual(wrong)).IsTrue();
            }

            AssertThat(ambiguous).IsEqual(3);
        }
        finally
        {
            Refii.Core.Engine_Title.Active = before;
        }
    }

    private static void DirtyPool(int bytes)
    {
        byte[] rented = ArrayPool<byte>.Shared.Rent(bytes);
        rented.AsSpan().Fill(0xCD);
        ArrayPool<byte>.Shared.Return(rented);
    }

    /// <summary>A plane that is off leaves its half of every block zero, whatever the pooled chain held.</summary>
    [TestCase]
    public void ASwitchedOffPlaneStaysZeroInADirtyBuffer()
    {
        DirtyPool(64 * 16);
        AssertThat(Engine_TexData.TryDecode(
            ConstantTexture(32, 32, 2, Engine_TexPlanes.CompConstantFill, 0), out TexSurface surface, out string error)).IsTrue();
        AssertThat(error).IsEqual(string.Empty);
        AssertThat(surface.Data.Length).IsEqual(64 * 16);
        for (int block = 0; block < 64; ++block)
        {
            // Codec 2 writes plane 0 to the block's second half: blue 0x7F as a 565 colour.
            AssertThat(BitConverter.ToUInt64(surface.Data, block * 16)).IsEqual(0UL);
            AssertThat(surface.Data[(block * 16) + 8]).IsEqual((byte)(0x7F >> 3));
        }
    }

    /// <summary>The pooled surface holds the same bytes as the kept one, however long its buffer is.</summary>
    [TestCase]
    public void APooledSurfaceIsTheSameBytesAsAKeptOne()
    {
        byte[] texture = ConstantTexture(32, 32, 2, Engine_TexPlanes.CompConstantFill, Engine_TexPlanes.CompConstantFill);
        AssertThat(Engine_TexData.TryDecode(texture, out TexSurface kept, out _)).IsTrue();
        AssertThat(Engine_TexData.TryDecodePooled(texture, out TexSurface pooled, out _)).IsTrue();
        AssertThat(pooled.Bytes.Length).IsEqual(kept.Data.Length);
        AssertThat(pooled.Bytes.SequenceEqual(kept.Data)).IsTrue();
        Engine_TexData.Release(pooled);
    }

    /// <summary>The BC4 index table agrees with the search it replaced, in every range an image can reach.</summary>
    [TestCase]
    public void Bc4IndicesAreTheNearestPaletteEntry()
    {
        var values = new byte[16];
        Span<int> palette = stackalloc int[8];
        for (int max = 1; max < 256; max += 3)
        {
            for (int min = 0; min < max; min += 5)
            {
                for (int i = 0; i < 16; ++i)
                {
                    values[i] = (byte)(min + ((max - min) * i / 15));
                }

                palette[0] = max;
                palette[1] = min;
                for (int p = 1; p <= 6; ++p)
                {
                    palette[p + 1] = (((7 - p) * max) + (p * min)) / 7;
                }

                ulong block = Engine_BcEncoder.Bc4Block(values, 1);
                for (int i = 0; i < 16; ++i)
                {
                    int best = 0;
                    int bestDistance = int.MaxValue;
                    for (int p = 0; p < 8; ++p)
                    {
                        int distance = Math.Abs(values[i] - palette[p]);
                        if (distance < bestDistance)
                        {
                            bestDistance = distance;
                            best = p;
                        }
                    }

                    AssertThat((int)((block >> (16 + (i * 3))) & 7)).IsEqual(best);
                }
            }
        }
    }

    /// <summary>Shrinking a plane where it lies gives what shrinking it into a new array gives.</summary>
    [TestCase]
    public void DownscaleInPlaceMatchesACopy()
    {
        var random = new Random(11);
        foreach ((int width, int height) in new[] { (1, 1), (1, 9), (9, 1), (8, 8), (7, 5), (32, 16) })
        {
            foreach (int channels in new[] { 1, 4 })
            {
                var source = new byte[width * height * channels];
                random.NextBytes(source);
                byte[] copied = Engine_TexMipGen.Downscale(source, width, height, channels);
                Engine_TexMipGen.Downscale(source, width, height, channels, source);
                AssertThat(source.AsSpan(0, copied.Length).SequenceEqual(copied)).IsTrue();
            }
        }
    }
}
