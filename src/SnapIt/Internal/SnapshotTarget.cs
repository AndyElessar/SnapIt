using System.ComponentModel;

namespace SnapIt.Internal;

/// <summary>
/// Location of a snapshot: the directory and the file name without .expected.txt / .received.txt.
/// The file name is <see cref="BaseName"/> followed by <see cref="Suffix"/>.
/// </summary>
/// <param name="Directory">Directory of the snapshot files. Created when it does not exist.</param>
/// <param name="BaseName"><c>{ClassName}.{MethodName}</c>, or the value of <c>WithFileName</c>.</param>
/// <param name="Suffix">Parameter part (<c>@p1=v1@p2=v2</c>, or <c>@name</c> from <c>WithParameterName</c>); empty when none.</param>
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
        string directory, string baseName, string?[] parameterNames, object?[]? values, string? root = null) =>
        new(directory, baseName, SnapshotNaming.BuildSuffix(baseName, parameterNames, values), root);

    /// <summary>Implements <c>WithFileName</c> for every builder.</summary>
    internal SnapshotTarget WithFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        return this with { BaseName = SnapshotNaming.SanitizeName(fileName) };
    }

    /// <summary>Implements <c>WithParameterName</c> for every builder.</summary>
    internal SnapshotTarget WithParameterName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return this with { Suffix = SnapshotNaming.ParameterNameSuffix(name) };
    }

    public string Name => BaseName + Suffix;

    public string RootDirectory => Root ?? Directory;

    public string ExpectedPath => Path.Combine(Directory, Name + ".expected.txt");

    public string ReceivedPath => Path.Combine(Directory, Name + ".received.txt");
}
