namespace Refii.BuildCache;

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

/// <summary>
/// Refuses a package with a library no player could use: one that brings its own <c>operator new</c>
/// and <c>delete</c>, or one built to start only with a copy of the saves.
/// </summary>
/// <remarks>
/// The operators: the program that loads our libraries is Godot's, whose .NET has bound the C++ standard library to
/// the C allocator before the first of them is there. A library with its own operators then frees
/// what the standard library allocated, or the other way round, and the process ends. The SDK's
/// option <c>REXGLUE_REPLACE_OPERATOR_NEW</c> has to stay off (<c>cmake/refii_build_sdk.cmake</c>).
/// The saves: <c>REFII_TRIAL_SAVES</c> of <c>core/trial_switches.h</c> refuses every start without a
/// marked trial folder, which no player has.
/// </remarks>
internal static class ShippedLibraryCheck
{
    /// <summary>The function under the SDK's operators, as Clang and GCC, and as MSVC, name it.</summary>
    private static readonly byte[][] HostAllocatorNames =
    {
        Encoding.ASCII.GetBytes("_ZN3rex6memory6detail8NewBlockE"),
        Encoding.ASCII.GetBytes("?NewBlock@detail@memory@rex@@"),
    };

    /// <summary>What the host says when a build with the save guard has no trial folder (refii_app.h).</summary>
    private static readonly byte[] TrialSavesRefusal =
        Encoding.ASCII.GetBytes("this build may not touch real saves");

    /// <summary>
    /// Looks at every library below <paramref name="root"/>, whatever system it is for.
    /// </summary>
    /// <returns>What is wrong with the first bad library, or <see langword="null"/>.</returns>
    public static string? FindFault(string root)
    {
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(file);
            bool library = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                           name.EndsWith(".dylib", StringComparison.Ordinal) ||
                           name.EndsWith(".so", StringComparison.Ordinal) ||
                           name.Contains(".so.", StringComparison.Ordinal);
            // The standard library is where the operators belong.
            if (!library ||
                name.StartsWith("libstdc++", StringComparison.Ordinal) ||
                name.StartsWith("libc++", StringComparison.Ordinal))
            {
                continue;
            }

            byte[] image = File.ReadAllBytes(file);
            if (FindDefinedOperator(image) is { } symbol)
            {
                return $"{file} defines {symbol}: it would free memory of the C++ standard library, " +
                       "or have its own freed by it.";
            }

            if (image.AsSpan().IndexOf(TrialSavesRefusal) >= 0)
            {
                return $"{file} was built with REFII_TRIAL_SAVES: no title would start for a player.";
            }

            // rexbase holds the function itself. Any other library that names it has the operators,
            // also where they are not exported (Windows).
            if (!name.Contains("rexbase", StringComparison.Ordinal) && NamesHostAllocator(image))
            {
                return $"{file} sends operator new to the SDK's host allocator: the SDK was built with " +
                       "REXGLUE_REPLACE_OPERATOR_NEW on.";
            }
        }

        return null;
    }

    private static bool NamesHostAllocator(ReadOnlySpan<byte> image)
    {
        foreach (byte[] name in HostAllocatorNames)
        {
            if (image.IndexOf(name) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The first operator new or delete a 64-bit little-endian ELF library exports.</summary>
    internal static string? FindDefinedOperator(ReadOnlySpan<byte> image)
    {
        const uint dynamicSymbols = 11;
        const int symbolSize = 24;
        if (image.Length < 64 || !image[..6].SequenceEqual(new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1 }))
        {
            return null;
        }

        long sections = BinaryPrimitives.ReadInt64LittleEndian(image[0x28..]);
        int sectionSize = BinaryPrimitives.ReadUInt16LittleEndian(image[0x3A..]);
        int sectionCount = BinaryPrimitives.ReadUInt16LittleEndian(image[0x3C..]);
        for (int i = 0; i < sectionCount; i++)
        {
            ReadOnlySpan<byte> section = image.Slice(checked((int)(sections + ((long)i * sectionSize))), sectionSize);
            if (BinaryPrimitives.ReadUInt32LittleEndian(section[4..]) != dynamicSymbols)
            {
                continue;
            }

            int linked = BinaryPrimitives.ReadInt32LittleEndian(section[0x28..]);
            ReadOnlySpan<byte> strings = Content(image, image.Slice(checked((int)(sections + ((long)linked * sectionSize))), sectionSize));
            ReadOnlySpan<byte> symbols = Content(image, section);
            for (int at = 0; at + symbolSize <= symbols.Length; at += symbolSize)
            {
                // Section 0: the symbol is wanted from another library, not defined here.
                if (BinaryPrimitives.ReadUInt16LittleEndian(symbols[(at + 6)..]) == 0)
                {
                    continue;
                }

                ReadOnlySpan<byte> name = strings[BinaryPrimitives.ReadInt32LittleEndian(symbols[at..])..];
                name = name[..name.IndexOf((byte)0)];
                if (name.StartsWith("_Znw"u8) || name.StartsWith("_Zna"u8) ||
                    name.StartsWith("_Zdl"u8) || name.StartsWith("_Zda"u8))
                {
                    return Encoding.ASCII.GetString(name);
                }
            }
        }

        return null;
    }

    private static ReadOnlySpan<byte> Content(ReadOnlySpan<byte> image, ReadOnlySpan<byte> section) =>
        image.Slice(
            checked((int)BinaryPrimitives.ReadInt64LittleEndian(section[0x18..])),
            checked((int)BinaryPrimitives.ReadInt64LittleEndian(section[0x20..])));
}
