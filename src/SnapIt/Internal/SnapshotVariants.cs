using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SnapIt.Internal;

/// <summary>
/// What a snapshot has separate files for (design.md §7.4). Each one adds a part to the file name,
/// in the order of the values.
/// </summary>
/// <remarks>Used by generated code. Not intended to be used by users directly.</remarks>
[Flags]
[EditorBrowsable(EditorBrowsableState.Never)]
public enum SnapshotVariants
{
    None = 0,
    TargetFramework = 1,
    OperatingSystem = 2,
    Architecture = 4,
}

/// <summary>The file name parts of the operating system and the CPU architecture that run the test.</summary>
internal static class SnapshotVariantNames
{
    private const SnapshotVariants Environment = SnapshotVariants.OperatingSystem | SnapshotVariants.Architecture;

    // One entry for each combination of the two; they do not change while the process runs.
    // The index is the two flags shifted by one bit, so it depends on their values 2 and 4.
    private static readonly string?[] EnvironmentParts = new string?[4];

    /// <summary>
    /// The parts for the operating system and the architecture, each with its dot; empty when
    /// <paramref name="variants"/> has neither. Cached, so these parts cost no new string for each file name.
    /// </summary>
    public static string EnvironmentPart(SnapshotVariants variants)
    {
        int index = (int)(variants & Environment) >> 1;
        return EnvironmentParts[index] ??=
            (variants.HasFlag(SnapshotVariants.OperatingSystem) ? "." + OperatingSystem : "")
            + (variants.HasFlag(SnapshotVariants.Architecture) ? "." + Architecture : "");
    }

    /// <summary>Throws for an operating system without a name here; SnapIt does not guess one.</summary>
    public static string OperatingSystem =>
        System.OperatingSystem.IsWindows() ? "windows"
        : System.OperatingSystem.IsLinux() ? "linux"
        : System.OperatingSystem.IsMacOS() ? "macos"
        : throw new SnapshotConfigurationException(
            $"PerOperatingSystem has no name for this operating system ({RuntimeInformation.OSDescription}). " +
            "It knows Windows, Linux and macOS. Use WithCaseName(...) to put the operating system in the name.");

    public static string Architecture { get; } = RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.X64 => "x64",
        System.Runtime.InteropServices.Architecture.X86 => "x86",
        System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
        System.Runtime.InteropServices.Architecture.Arm => "arm",
        System.Runtime.InteropServices.Architecture other => other.ToString().ToLowerInvariant(),
    };
}
