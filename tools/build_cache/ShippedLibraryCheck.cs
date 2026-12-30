namespace Refii.BuildCache;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

/// <summary>
/// Refuses a package with a library no player could use: one that brings its own <c>operator new</c>
/// and <c>delete</c>, one built to start only with a copy of the saves, or one that needs a library
/// neither the package nor the system has.
/// </summary>
/// <remarks>
/// The operators: the program that loads our libraries is Godot's, whose .NET has bound the C++ standard library to
/// the C allocator before the first of them is there. A library with its own operators then frees
/// what the standard library allocated, or the other way round, and the process ends. The SDK's
/// option <c>REXGLUE_REPLACE_OPERATOR_NEW</c> has to stay off (<c>cmake/refii_build_sdk.cmake</c>).
/// The saves: <c>REFII_TRIAL_SAVES</c> of <c>core/trial_switches.h</c> refuses every start without a
/// marked trial folder, which no player has.
/// The needed libraries: Linux and Windows. macOS load commands are not read.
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

    /// <summary>What every Linux system our packages run on has.</summary>
    private static readonly HashSet<string> LinuxSystemLibraries = new(StringComparer.Ordinal)
    {
        "ld-linux-aarch64.so.1", "ld-linux-x86-64.so.2", "libc.so.6", "libdl.so.2", "libgcc_s.so.1",
        "libm.so.6", "libpthread.so.0", "librt.so.1", "libstdc++.so.6",
    };

    /// <summary>
    /// Looks at every library below <paramref name="root"/>, whatever system it is for.
    /// </summary>
    /// <returns>What is wrong with the first bad library, or <see langword="null"/>.</returns>
    public static string? FindFault(string root)
    {
        string[] files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
        var shipped = new HashSet<string>(files.Select(file => Path.GetFileName(file)), StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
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

            if (FindMissingLibrary(file, image, shipped) is { } missing)
            {
                return $"{file} needs {missing}, which is not in the package and not part of the system.";
            }
        }

        return null;
    }

    private static string? FindMissingLibrary(string file, ReadOnlySpan<byte> image, HashSet<string> shipped)
    {
        if (IsElf64(image))
        {
            return ReadNeededLibraries(image).Find(name => !shipped.Contains(name) && !LinuxSystemLibraries.Contains(name));
        }

        // Only a Windows PC can say what Windows has. api-ms-win and ext-ms are names, not files.
        if (OperatingSystem.IsWindows() && StagePackageCommand.TryReadPeImportsManaged(file, out List<string> imports))
        {
            return imports.Find(name => !shipped.Contains(name) &&
                                        !name.StartsWith("api-ms-win-", StringComparison.OrdinalIgnoreCase) &&
                                        !name.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase) &&
                                        !File.Exists(Path.Combine(Environment.SystemDirectory, name)));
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
        if (!IsElf64(image))
        {
            return null;
        }

        int sectionCount = SectionCount(image);
        for (int i = 0; i < sectionCount; i++)
        {
            ReadOnlySpan<byte> section = Section(image, i);
            if (BinaryPrimitives.ReadUInt32LittleEndian(section[4..]) != dynamicSymbols)
            {
                continue;
            }

            ReadOnlySpan<byte> strings = LinkedContent(image, section);
            ReadOnlySpan<byte> symbols = Content(image, section);
            for (int at = 0; at + symbolSize <= symbols.Length; at += symbolSize)
            {
                // Section 0: the symbol is wanted from another library, not defined here.
                if (BinaryPrimitives.ReadUInt16LittleEndian(symbols[(at + 6)..]) == 0)
                {
                    continue;
                }

                ReadOnlySpan<byte> name = NameAt(strings, BinaryPrimitives.ReadInt32LittleEndian(symbols[at..]));
                if (name.StartsWith("_Znw"u8) || name.StartsWith("_Zna"u8) ||
                    name.StartsWith("_Zdl"u8) || name.StartsWith("_Zda"u8))
                {
                    return Encoding.ASCII.GetString(name);
                }
            }
        }

        return null;
    }

    /// <summary>The libraries a 64-bit little-endian ELF library cannot be loaded without.</summary>
    internal static List<string> ReadNeededLibraries(ReadOnlySpan<byte> image)
    {
        const uint dynamicEntries = 6;
        const long needed = 1;
        const int entrySize = 16;
        var names = new List<string>();
        int sectionCount = IsElf64(image) ? SectionCount(image) : 0;
        for (int i = 0; i < sectionCount; i++)
        {
            ReadOnlySpan<byte> section = Section(image, i);
            if (BinaryPrimitives.ReadUInt32LittleEndian(section[4..]) != dynamicEntries)
            {
                continue;
            }

            ReadOnlySpan<byte> strings = LinkedContent(image, section);
            ReadOnlySpan<byte> entries = Content(image, section);
            for (int at = 0; at + entrySize <= entries.Length; at += entrySize)
            {
                if (BinaryPrimitives.ReadInt64LittleEndian(entries[at..]) == needed)
                {
                    int name = checked((int)BinaryPrimitives.ReadInt64LittleEndian(entries[(at + 8)..]));
                    names.Add(Encoding.ASCII.GetString(NameAt(strings, name)));
                }
            }
        }

        return names;
    }

    private static bool IsElf64(ReadOnlySpan<byte> image) =>
        image.Length >= 64 && image[..6].SequenceEqual(new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1 });

    private static int SectionCount(ReadOnlySpan<byte> image) => BinaryPrimitives.ReadUInt16LittleEndian(image[0x3C..]);

    private static ReadOnlySpan<byte> Section(ReadOnlySpan<byte> image, int index)
    {
        long sections = BinaryPrimitives.ReadInt64LittleEndian(image[0x28..]);
        int size = BinaryPrimitives.ReadUInt16LittleEndian(image[0x3A..]);
        return image.Slice(checked((int)(sections + ((long)index * size))), size);
    }

    /// <summary>The string table a section names as its own.</summary>
    private static ReadOnlySpan<byte> LinkedContent(ReadOnlySpan<byte> image, ReadOnlySpan<byte> section) =>
        Content(image, Section(image, BinaryPrimitives.ReadInt32LittleEndian(section[0x28..])));

    private static ReadOnlySpan<byte> NameAt(ReadOnlySpan<byte> strings, int at)
    {
        ReadOnlySpan<byte> name = strings[at..];
        return name[..name.IndexOf((byte)0)];
    }

    private static ReadOnlySpan<byte> Content(ReadOnlySpan<byte> image, ReadOnlySpan<byte> section) =>
        image.Slice(
            checked((int)BinaryPrimitives.ReadInt64LittleEndian(section[0x18..])),
            checked((int)BinaryPrimitives.ReadInt64LittleEndian(section[0x20..])));
}
