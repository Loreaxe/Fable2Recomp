using System.Collections.Generic;

namespace Refii.Recompile;

/// <summary>
/// The shipped libraries a title's game module is linked against, by base name. Stated once for the
/// desktop and the Android build.
/// </summary>
public static class PayloadLibraries
{
    /// <summary>
    /// The ReXGlue libraries the module binds. ReXGlue 0.16 is several libraries where 0.10 was one:
    /// the kernel and Xbox exports the game imports, and the PPC helpers the generated code calls.
    /// The same list is LINK_LIBRARIES in cmake/refii_finalize_windows_install_inputs.cmake.
    /// </summary>
    public static IReadOnlyList<string> Sdk { get; } = new[] { "rexkernel", "rexxam", "rexppc", "rexbase" };

    /// <summary>Our own shared library, the host side of the payload's C bridge.</summary>
    public const string Runtime = "refii_runtime";

    /// <summary>The title's instance library.</summary>
    public const string Vfs = "refii_vfs";

    /// <summary>The names of the libraries that ReXGlue 0.10 and builds on it shipped and this one does not.</summary>
    public static IReadOnlyList<string> Retired { get; } = new[] { "rexruntime", "refii_core" };

    /// <summary>The libraries to link, in order.</summary>
    /// <param name="hasVfs">Whether the title has an instance library of its own.</param>
    public static IEnumerable<string> Linked(bool hasVfs)
    {
        foreach (string name in Sdk)
        {
            yield return name;
        }

        yield return Runtime;
        if (hasVfs)
        {
            yield return Vfs;
        }
    }
}
