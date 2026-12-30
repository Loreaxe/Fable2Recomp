namespace Refii.BuildCache;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// Outcome of running <see cref="GodotBinaryPatcher.PatchScRgbBlit"/> against an exported Godot executable.
/// </summary>
public enum ScRgbBlitPatchStatus
{
    /// <summary>Stock <c>vec3(0.0)</c> clamp in embedded <c>blit.glsl</c> was replaced in-place.</summary>
    Patched,

    /// <summary>Executable already contains the patched signed scRGB clamp.</summary>
    AlreadyPatched,

    /// <summary>
    /// Executable contains <c>blit.glsl</c> (<c>COLOR_SPACE_REC709_LINEAR</c>) without the stock
    /// <c>vec3(0.0)</c> clamp (e.g., upstream Godot fixed scRGB negative channel handling).
    /// </summary>
    AlreadyUpstreamFixed,

    /// <summary>Neither the stock clamp nor the <c>COLOR_SPACE_REC709_LINEAR</c> anchor was found.</summary>
    TargetNotFound,
}

/// <summary>
/// Structured result returned by <see cref="GodotBinaryPatcher.PatchScRgbBlit"/>.
/// </summary>
/// <param name="Status">Classification of the executable after inspection/patching.</param>
/// <param name="PatchedCount">Number of <c>blit.glsl</c> clamp occurrences replaced in-place.</param>
/// <param name="PeChecksumUpdated">Whether a non-zero PE Optional Header checksum was recomputed.</param>
public readonly record struct ScRgbBlitPatchResult(
    ScRgbBlitPatchStatus Status,
    int PatchedCount,
    bool PeChecksumUpdated);

/// <summary>
/// Outcome of running <see cref="GodotBinaryPatcher.PatchUtf8CodePage"/> against an exported Windows executable.
/// </summary>
public enum Utf8CodePagePatchStatus
{
    /// <summary>The exporter's application manifest was replaced in-place by the UTF-8 one.</summary>
    Patched,

    /// <summary>The executable already states an <c>activeCodePage</c> (patched before, or by the engine).</summary>
    AlreadyPresent,

    /// <summary>Neither the exporter's manifest nor an <c>activeCodePage</c> entry was found.</summary>
    ManifestNotFound,

    /// <summary>The exporter's manifest was found more than once; nothing was written.</summary>
    Ambiguous,

    /// <summary>The executable is signed; a change would break the signature, so nothing was written.</summary>
    Signed,
}

/// <summary>
/// Applies deterministic, length-preserving binary patches to exported Godot executables so prebuilt
/// templates work without compiling Godot from source.
/// </summary>
public static class GodotBinaryPatcher
{
    /// <summary>
    /// Stock Godot 4.x <c>blit.glsl</c> clamp inside <c>COLOR_SPACE_REC709_LINEAR</c> that zeroes out
    /// negative linear scRGB channels needed for true Display-P3 / Rec.2020 wide gamut (69 ASCII bytes).
    /// </summary>
    internal const string OriginalClampText =
        "color.rgb = clamp(color.rgb, vec3(0.0), vec3(data.output_max_value));";

    /// <summary>
    /// Exact 69-byte replacement preserving negative linear scRGB channels within
    /// <c>[-data.output_max_value, +data.output_max_value]</c>. Standard GLSL 4.50 with zero file-size or offset shift.
    /// </summary>
    internal const string PatchedClampText =
        "float _rf=data.output_max_value;color.rgb=clamp(color.rgb,-_rf,_rf); ";

    /// <summary>
    /// Alternative clamp emitted by source patch <c>0018-hdr-scrgb-wide-gamut.diff</c>.
    /// </summary>
    internal const string SourcePatchedClampText =
        "clamp(color.rgb, vec3(-data.output_max_value), vec3(data.output_max_value))";

    internal const string BlitAnchorText = "COLOR_SPACE_REC709_LINEAR";

    private static readonly byte[] OriginalClampBytes = Encoding.ASCII.GetBytes(OriginalClampText);
    private static readonly byte[] PatchedClampBytes = Encoding.ASCII.GetBytes(PatchedClampText);
    private static readonly byte[] SourcePatchedClampBytes = Encoding.ASCII.GetBytes(SourcePatchedClampText);
    private static readonly byte[] BlitAnchorBytes = Encoding.ASCII.GetBytes(BlitAnchorText);

    /// <summary>
    /// The application manifest Godot 4.8's exporter writes into a Windows executable
    /// (<c>platform/windows/export/template_modifier.cpp</c>, <c>_create_manifest_info</c>).
    /// </summary>
    internal const string ExporterManifestText =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
        "<assembly xmlns=\"urn:schemas-microsoft-com:asm.v1\" manifestVersion=\"1.0\">\n" +
        "\t<application xmlns=\"urn:schemas-microsoft-com:asm.v3\">\n" +
        "\t\t<windowsSettings xmlns:ws2=\"http://schemas.microsoft.com/SMI/2016/WindowsSettings\">\n" +
        "\t\t\t<ws2:longPathAware>true</ws2:longPathAware>\n" +
        "\t\t</windowsSettings>\n" +
        "\t</application>\n" +
        "\t<dependency>\n" +
        "\t\t<dependentAssembly>\n" +
        "\t\t\t<assemblyIdentity type='win32' name='Microsoft.Windows.Common-Controls' version='6.0.0.0' processorArchitecture='*' publicKeyToken='6595b64144ccf1df' language='*'/>\n" +
        "\t\t</dependentAssembly>\n" +
        "\t</dependency>\n" +
        "</assembly>";

    /// <summary>
    /// The same manifest plus <c>activeCodePage</c> UTF-8, which makes every narrow-character Windows
    /// call and C++ path conversion in the process read UTF-8, the form the launcher passes paths in.
    /// Without it a folder name outside the system code page is misread. Windows before 10 version 1903
    /// ignores the entry. Without layout and with <c>application</c> in the assembly's own namespace,
    /// as in Microsoft's sample for this setting, it fits the space the exporter's text takes.
    /// </summary>
    internal const string Utf8ManifestText =
        "<assembly xmlns=\"urn:schemas-microsoft-com:asm.v1\" manifestVersion=\"1.0\">" +
        "<application><windowsSettings>" +
        "<longPathAware xmlns=\"http://schemas.microsoft.com/SMI/2016/WindowsSettings\">true</longPathAware>" +
        "<activeCodePage xmlns=\"http://schemas.microsoft.com/SMI/2019/WindowsSettings\">UTF-8</activeCodePage>" +
        "</windowsSettings></application>" +
        "<dependency><dependentAssembly>" +
        "<assemblyIdentity type='win32' name='Microsoft.Windows.Common-Controls' version='6.0.0.0' processorArchitecture='*' publicKeyToken='6595b64144ccf1df' language='*'/>" +
        "</dependentAssembly></dependency></assembly>";

    internal const string ActiveCodePageClosingTag = "activeCodePage>";

    private static readonly byte[] ExporterManifestBytes = Encoding.ASCII.GetBytes(ExporterManifestText);
    private static readonly byte[] Utf8ManifestBytes =
        Encoding.ASCII.GetBytes(Utf8ManifestText.PadRight(ExporterManifestText.Length));

    static GodotBinaryPatcher()
    {
        if (Utf8ManifestBytes.Length != ExporterManifestBytes.Length)
        {
            throw new InvalidOperationException(
                $"In-place manifest byte length mismatch: exporter={ExporterManifestBytes.Length}, UTF-8={Utf8ManifestBytes.Length}.");
        }

        if (OriginalClampBytes.Length != PatchedClampBytes.Length)
        {
            throw new InvalidOperationException(
                $"In-place patch byte length mismatch: original={OriginalClampBytes.Length}, patched={PatchedClampBytes.Length}.");
        }
    }

    /// <summary>
    /// Scans <paramref name="binaryPath"/> and replaces every occurrence of the stock <c>blit.glsl</c>
    /// <c>vec3(0.0)</c> clamp in-place with the signed symmetric scRGB clamp of identical byte length.
    /// Safe across PE (Windows), ELF (Linux), and multi-slice Universal Mach-O (macOS) executables.
    /// </summary>
    /// <param name="binaryPath">Path to the exported Godot game executable.</param>
    /// <returns>Summary of what was found and patched.</returns>
    public static ScRgbBlitPatchResult PatchScRgbBlit(string binaryPath)
    {
        if (string.IsNullOrWhiteSpace(binaryPath) || !File.Exists(binaryPath))
        {
            throw new FileNotFoundException($"Exported Godot executable not found: '{binaryPath}'.", binaryPath);
        }

        const int chunkSize = 1024 * 1024;
        const int overlap = 128;
        byte[] buffer = new byte[chunkSize + overlap];

        var originalOffsets = new List<long>();
        bool sawPatched = false;
        bool sawSourcePatched = false;
        bool sawBlitAnchor = false;

        using var stream = new FileStream(binaryPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 65536);

        long windowStartOffset = 0;
        int carry = 0;
        while (true)
        {
            int read = stream.Read(buffer, carry, chunkSize);
            if (read <= 0)
            {
                break;
            }

            int total = carry + read;
            ReadOnlySpan<byte> window = buffer.AsSpan(0, total);

            CollectMatchOffsets(window, OriginalClampBytes, windowStartOffset, originalOffsets);

            if (!sawPatched && window.IndexOf(PatchedClampBytes) >= 0)
            {
                sawPatched = true;
            }

            if (!sawSourcePatched && window.IndexOf(SourcePatchedClampBytes) >= 0)
            {
                sawSourcePatched = true;
            }

            if (!sawBlitAnchor && window.IndexOf(BlitAnchorBytes) >= 0)
            {
                sawBlitAnchor = true;
            }

            if (read < chunkSize)
            {
                break;
            }

            int nextCarry = Math.Min(overlap, total);
            Buffer.BlockCopy(buffer, total - nextCarry, buffer, 0, nextCarry);
            windowStartOffset += total - nextCarry;
            carry = nextCarry;
        }

        if (originalOffsets.Count > 0)
        {
            foreach (long offset in originalOffsets)
            {
                stream.Position = offset;
                stream.Write(PatchedClampBytes, 0, PatchedClampBytes.Length);
            }

            stream.Flush();
            bool peUpdated = TryUpdatePeChecksum(stream);
            return new ScRgbBlitPatchResult(ScRgbBlitPatchStatus.Patched, originalOffsets.Count, peUpdated);
        }

        if (sawPatched || sawSourcePatched)
        {
            return new ScRgbBlitPatchResult(ScRgbBlitPatchStatus.AlreadyPatched, 0, false);
        }

        if (sawBlitAnchor)
        {
            return new ScRgbBlitPatchResult(ScRgbBlitPatchStatus.AlreadyUpstreamFixed, 0, false);
        }

        return new ScRgbBlitPatchResult(ScRgbBlitPatchStatus.TargetNotFound, 0, false);
    }

    /// <summary>
    /// Replaces the application manifest of the exported Windows executable <paramref name="binaryPath"/>
    /// in-place with <see cref="Utf8ManifestText"/>. No size or offset in the file changes.
    /// </summary>
    /// <param name="binaryPath">Path to the exported Windows executable.</param>
    /// <returns>What was found; only <see cref="Utf8CodePagePatchStatus.Patched"/> wrote to the file.</returns>
    public static Utf8CodePagePatchStatus PatchUtf8CodePage(string binaryPath)
    {
        if (string.IsNullOrWhiteSpace(binaryPath) || !File.Exists(binaryPath))
        {
            throw new FileNotFoundException($"Exported Godot executable not found: '{binaryPath}'.", binaryPath);
        }

        using var stream = new FileStream(binaryPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 65536);
        if (!TryReadResourceSection(stream, out long sectionOffset, out byte[] resources))
        {
            return Utf8CodePagePatchStatus.ManifestNotFound;
        }

        int first = resources.AsSpan().IndexOf(ExporterManifestBytes);
        if (first < 0)
        {
            return resources.AsSpan().IndexOf(Encoding.ASCII.GetBytes(ActiveCodePageClosingTag)) >= 0
                ? Utf8CodePagePatchStatus.AlreadyPresent
                : Utf8CodePagePatchStatus.ManifestNotFound;
        }

        if (resources.AsSpan(first + ExporterManifestBytes.Length).IndexOf(ExporterManifestBytes) >= 0)
        {
            return Utf8CodePagePatchStatus.Ambiguous;
        }

        if (TryReadPeChecksumInfo(stream, out _, out _, out uint certificateSize) && certificateSize != 0)
        {
            return Utf8CodePagePatchStatus.Signed;
        }

        stream.Position = sectionOffset + first;
        stream.Write(Utf8ManifestBytes);
        stream.Flush();
        TryUpdatePeChecksum(stream);
        return Utf8CodePagePatchStatus.Patched;
    }

    /// <summary>Reads the <c>.rsrc</c> section, so that the game data behind it is never searched.</summary>
    private static bool TryReadResourceSection(Stream stream, out long sectionOffset, out byte[] data)
    {
        sectionOffset = 0;
        data = [];
        if (!TryReadPeChecksumInfo(stream, out long checksumOffset, out _, out _))
        {
            return false;
        }

        long optionalHeader = checksumOffset - 64;
        Span<byte> coff = stackalloc byte[20];
        stream.Position = optionalHeader - 20;
        if (!ReadExact(stream, coff))
        {
            return false;
        }

        int sections = BinaryPrimitives.ReadUInt16LittleEndian(coff.Slice(2, 2));
        stream.Position = optionalHeader + BinaryPrimitives.ReadUInt16LittleEndian(coff.Slice(16, 2));
        Span<byte> section = stackalloc byte[40];
        for (int i = 0; i < sections; i++)
        {
            if (!ReadExact(stream, section))
            {
                return false;
            }

            if (!section[..8].SequenceEqual(".rsrc\0\0\0"u8))
            {
                continue;
            }

            uint size = BinaryPrimitives.ReadUInt32LittleEndian(section.Slice(16, 4));
            sectionOffset = BinaryPrimitives.ReadUInt32LittleEndian(section.Slice(20, 4));
            if (size > int.MaxValue || sectionOffset + size > stream.Length)
            {
                return false;
            }

            data = new byte[size];
            stream.Position = sectionOffset;
            return ReadExact(stream, data);
        }

        return false;
    }

    private static void CollectMatchOffsets(
        ReadOnlySpan<byte> window,
        ReadOnlySpan<byte> pattern,
        long windowStartOffset,
        List<long> results)
    {
        int searchStart = 0;
        while (searchStart <= window.Length - pattern.Length)
        {
            int rel = window.Slice(searchStart).IndexOf(pattern);
            if (rel < 0)
            {
                break;
            }

            long absoluteOffset = windowStartOffset + searchStart + rel;
            if (results.Count == 0 || results[results.Count - 1] != absoluteOffset)
            {
                results.Add(absoluteOffset);
            }

            searchStart += rel + pattern.Length;
        }
    }

    internal static bool TryReadPeChecksumInfo(
        Stream stream,
        out long checksumOffset,
        out uint existingChecksum,
        out uint certificateSize)
    {
        checksumOffset = 0;
        existingChecksum = 0;
        certificateSize = 0;

        if (stream.Length < 0x40 + 4)
        {
            return false;
        }

        Span<byte> dos = stackalloc byte[0x40];
        stream.Position = 0;
        if (!ReadExact(stream, dos))
        {
            return false;
        }

        // 'MZ'
        if (dos[0] != 0x4D || dos[1] != 0x5A)
        {
            return false;
        }

        uint peOffset = BinaryPrimitives.ReadUInt32LittleEndian(dos.Slice(0x3C, 4));
        if (peOffset < 0x40 || peOffset > stream.Length - 24 - 96)
        {
            return false;
        }

        Span<byte> peAndCoff = stackalloc byte[24];
        stream.Position = peOffset;
        if (!ReadExact(stream, peAndCoff))
        {
            return false;
        }

        // "PE\0\0"
        if (peAndCoff[0] != 0x50 || peAndCoff[1] != 0x45 || peAndCoff[2] != 0x00 || peAndCoff[3] != 0x00)
        {
            return false;
        }

        ushort sizeOfOptionalHeader = BinaryPrimitives.ReadUInt16LittleEndian(peAndCoff.Slice(20, 2));
        long optOffset = peOffset + 24;
        if (sizeOfOptionalHeader < 96 || optOffset + sizeOfOptionalHeader > stream.Length)
        {
            return false;
        }

        Span<byte> opt = stackalloc byte[Math.Min((int)sizeOfOptionalHeader, 160)];
        stream.Position = optOffset;
        if (!ReadExact(stream, opt))
        {
            return false;
        }

        ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(opt.Slice(0, 2));
        int numRvaOffset;
        int certSizeOptOffset;
        if (magic == 0x010B)
        {
            // PE32
            numRvaOffset = 92;
            certSizeOptOffset = 132;
        }
        else if (magic == 0x020B)
        {
            // PE32+
            numRvaOffset = 108;
            certSizeOptOffset = 148;
        }
        else
        {
            return false;
        }

        if (opt.Length < numRvaOffset + 4)
        {
            return false;
        }

        checksumOffset = optOffset + 64;
        existingChecksum = BinaryPrimitives.ReadUInt32LittleEndian(opt.Slice(64, 4));

        uint numberOfRvaAndSizes = BinaryPrimitives.ReadUInt32LittleEndian(opt.Slice(numRvaOffset, 4));
        if (numberOfRvaAndSizes > 4 && opt.Length >= certSizeOptOffset + 4)
        {
            certificateSize = BinaryPrimitives.ReadUInt32LittleEndian(opt.Slice(certSizeOptOffset, 4));
        }

        return true;
    }

    internal static uint ComputePeChecksum(Stream stream, long checksumOffset)
    {
        const int chunkSize = 65536;
        byte[] buffer = new byte[chunkSize];
        ulong sum = 0;
        long pos = 0;
        bool hasPendingByte = false;
        byte pendingByte = 0;

        stream.Position = 0;
        while (true)
        {
            int read = stream.Read(buffer, 0, buffer.Length);
            if (read <= 0)
            {
                break;
            }

            // Zero out the 4 CheckSum bytes in-flight if they intersect this chunk.
            long chunkEnd = pos + read;
            if (chunkEnd > checksumOffset && pos < checksumOffset + 4)
            {
                long zStart = Math.Max(pos, checksumOffset);
                long zEnd = Math.Min(chunkEnd, checksumOffset + 4);
                for (long z = zStart; z < zEnd; z++)
                {
                    buffer[z - pos] = 0;
                }
            }

            int idx = 0;
            if (hasPendingByte)
            {
                sum += (ushort)(pendingByte | (buffer[0] << 8));
                hasPendingByte = false;
                idx = 1;
            }

            for (; idx + 1 < read; idx += 2)
            {
                sum += BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(idx, 2));
            }

            if (idx < read)
            {
                pendingByte = buffer[idx];
                hasPendingByte = true;
            }

            pos = chunkEnd;
        }

        if (hasPendingByte)
        {
            sum += pendingByte;
        }

        while ((sum >> 16) != 0)
        {
            sum = (sum & 0xFFFFUL) + (sum >> 16);
        }

        return unchecked((uint)(sum + (ulong)stream.Length));
    }

    private static bool TryUpdatePeChecksum(Stream stream)
    {
        if (!TryReadPeChecksumInfo(stream, out long checksumOffset, out uint existingChecksum, out uint certificateSize))
        {
            return false;
        }

        // Only update unsigned binaries that originally populated a PE checksum.
        // Never silently modify Authenticode-signed executables.
        if (certificateSize != 0 || existingChecksum == 0)
        {
            return false;
        }

        uint updatedChecksum = ComputePeChecksum(stream, checksumOffset);
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, updatedChecksum);
        stream.Position = checksumOffset;
        stream.Write(bytes);
        stream.Flush();
        return true;
    }

    private static bool ReadExact(Stream stream, Span<byte> destination)
    {
        int offset = 0;
        while (offset < destination.Length)
        {
            int read = stream.Read(destination.Slice(offset));
            if (read <= 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }
}
