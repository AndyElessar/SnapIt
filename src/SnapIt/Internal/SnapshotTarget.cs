using System.ComponentModel;

namespace SnapIt.Internal;

/// <summary>
/// Location of a snapshot: the directory and the base file name (without .expected.txt / .received.txt).
/// </summary>
/// <param name="Directory">Directory of the snapshot files. Created when it does not exist.</param>
/// <param name="Name">Base file name.</param>
/// <param name="Root">
/// Directory that must already exist (the test source or project directory). A missing root means the
/// tests run without their source code. Defaults to <paramref name="Directory"/>.
/// </param>
/// <remarks>Used by generated code. Not intended to be called by users directly.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct SnapshotTarget(string Directory, string Name, string? Root = null)
{
    /// <summary>Creates a target for a parameterized test, appending the <c>@param=value@...</c> suffix.</summary>
    /// <param name="parameterNames">Test method parameter names; null marks a parameter excluded from the name.</param>
    /// <param name="values">Argument values of the current test, read from the test framework.</param>
    public static SnapshotTarget ForTest(
        string directory, string baseName, string?[] parameterNames, object?[]? values, string? root = null) =>
        new(directory, SnapshotNaming.Build(baseName, parameterNames, values), root);

    public string RootDirectory => Root ?? Directory;

    public string ExpectedPath => Path.Combine(Directory, Name + ".expected.txt");

    public string ReceivedPath => Path.Combine(Directory, Name + ".received.txt");
}
