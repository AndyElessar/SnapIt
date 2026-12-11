using System.Buffers;
using System.ComponentModel;

namespace SnapIt.Internal;

/// <summary>
/// Location of a snapshot: the directory and the file name without .expected.txt / .received.txt
/// (or .json / .bin, see <see cref="SnapshotFormat"/>).
/// The file name is <see cref="BaseName"/> followed by <see cref="Suffix"/> and the parts of
/// <see cref="Variants"/>.
/// </summary>
/// <param name="Directory">Directory of the snapshot files. Created when it does not exist.</param>
/// <param name="BaseName"><c>{ClassName}.{MethodName}</c>, or the value of <c>WithName</c>.</param>
/// <param name="Suffix">Parameter part (<c>@p1=v1@p2=v2</c>, or <c>@name</c> from <c>WithCaseName</c>); empty when none.</param>
/// <param name="Root">
/// Directory that must already exist (the test source or project directory). A missing root means the
/// tests run without their source code. Defaults to <paramref name="Directory"/>.
/// </param>
/// <remarks>Used by generated code. Not intended to be called by users directly.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct SnapshotTarget(string Directory, string BaseName, string Suffix = "", string? Root = null)
{
    /// <summary>Creates a target for a parameterized test, with the <c>@param=value@...</c> suffix.</summary>
    /// <param name="parameterNames">Test method parameter names; null marks a parameter excluded from the name.</param>
    /// <param name="values">Argument values of the current test, read from the test framework.</param>
    public static SnapshotTarget ForTest(
        string directory, string baseName, string?[] parameterNames, object?[]? values, string? root = null)
    {
        string rawParameters = SnapshotNaming.BuildRawSuffix(baseName, parameterNames, values);
        return new(directory, baseName, SnapshotNaming.BuildSuffix(baseName, parameterNames, values), root)
        {
            RawSuffix = rawParameters,
            RawParameters = rawParameters,
        };
    }

    /// <summary>Implements <c>WithName</c> for every builder.</summary>
    internal SnapshotTarget WithName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return this with { BaseName = SnapshotNaming.SanitizeName(name), RawBaseName = name };
    }

    /// <summary>
    /// Implements <c>WithCaseName</c> for every builder. The raw suffix keeps the test's argument
    /// values, so two cases with different values but the same case name collide (design.md §8).
    /// </summary>
    internal SnapshotTarget WithCaseName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string rawCase = name.Length == 0 ? "" : "@" + name;
        string rawSuffix = string.IsNullOrEmpty(RawParameters) ? rawCase : $"{rawCase} ({RawParameters})";
        return this with { Suffix = SnapshotNaming.CaseNameSuffix(name), RawSuffix = rawSuffix };
    }

    /// <summary>The base name before it was made shell-safe; null when it needed no change.</summary>
    internal string? RawBaseName { get; init; }

    /// <summary>The suffix before values were made shell-safe and cut; null when it needed no change.</summary>
    internal string? RawSuffix { get; init; }

    /// <summary>The test's parameter part before values were made shell-safe and cut; null when not a parameterized test.</summary>
    internal string? RawParameters { get; init; }

    /// <summary>
    /// The target framework of the test project (<c>net10.0</c>); null when the generator could not
    /// read it. It is only a part of the name with <see cref="SnapshotVariants.TargetFramework"/>.
    /// </summary>
    public string? TargetFramework { get; init; }

    /// <summary>What the snapshot has separate files for (design.md §7.4).</summary>
    public SnapshotVariants Variants { get; init; }

    /// <summary>Implements <c>PerTargetFramework</c>, <c>PerOperatingSystem</c> and <c>PerArchitecture</c> for every builder.</summary>
    internal SnapshotTarget WithVariant(SnapshotVariants variant, bool enabled)
    {
        if (enabled && variant == SnapshotVariants.TargetFramework && TargetFramework is null)
        {
            throw new SnapshotConfigurationException(
                $"PerTargetFramework needs the target framework of the test project for snapshot '{Name}', " +
                "but the build did not give it to the SnapIt generator. Build the project with MSBuild.");
        }

        return this with { Variants = enabled ? Variants | variant : Variants & ~variant };
    }

    /// <summary>The parts always have the same order: target framework, operating system, architecture.</summary>
    private string VariantPart
    {
        get
        {
            if (Variants == SnapshotVariants.None)
            {
                return "";
            }

            string part = "";
            if (Variants.HasFlag(SnapshotVariants.TargetFramework))
            {
                part += "." + TargetFramework;
            }

            if (Variants.HasFlag(SnapshotVariants.OperatingSystem))
            {
                part += "." + SnapshotVariantNames.OperatingSystem;
            }

            if (Variants.HasFlag(SnapshotVariants.Architecture))
            {
                part += "." + SnapshotVariantNames.Architecture;
            }

            return part;
        }
    }

    public string Name => BaseName + Suffix + VariantPart;

    /// <summary>
    /// What the name stands for, before anything was replaced or cut. Two snapshots with the same
    /// file name but different raw names collide (see <see cref="SnapshotNameRegistry"/>).
    /// </summary>
    internal string RawName => (RawBaseName ?? BaseName) + (RawSuffix ?? Suffix) + VariantPart;

    public string RootDirectory => Root ?? Directory;

    /// <summary>Set by the entry point (design.md §7.1): it decides the file extension.</summary>
    internal SnapshotFormat Format { get; init; }

    /// <summary>The extension from <c>WithExtension</c>, with its dot; null for the extension of the format.</summary>
    private string? CustomExtension { get; init; }

    /// <summary>
    /// Implements <c>WithExtension</c> for every builder (design.md §7.1). Only letters and digits,
    /// so the CLI can always cut the name from the file name.
    /// </summary>
    internal SnapshotTarget WithExtension(string extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        string name = extension.StartsWith('.') ? extension[1..] : extension;
        if (name.Length == 0 || name.AsSpan().ContainsAnyExcept(ExtensionChars))
        {
            throw new ArgumentException(
                $"The extension '{extension}' is not valid: use letters and digits only, for example \"xml\".", nameof(extension));
        }

        return this with { CustomExtension = "." + name };
    }

    private static readonly SearchValues<char> ExtensionChars =
        SearchValues.Create("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz");

    internal string Extension => CustomExtension ?? Format switch
    {
        SnapshotFormat.Json => ".json",
        SnapshotFormat.Binary => ".bin",
        _ => ".txt",
    };

    public string ExpectedPath => Path.Combine(Directory, Name + ".expected" + Extension);

    public string ReceivedPath => Path.Combine(Directory, Name + ".received" + Extension);
}
