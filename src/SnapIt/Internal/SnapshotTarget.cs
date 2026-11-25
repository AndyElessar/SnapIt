using System.ComponentModel;

namespace SnapIt.Internal;

/// <summary>
/// Location of a snapshot: the directory and the base file name (without .expected.txt / .received.txt).
/// </summary>
/// <remarks>Used by generated code. Not intended to be called by users directly.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct SnapshotTarget(string Directory, string Name)
{
    /// <summary>Creates a target for a parameterized test, appending the <c>@param=value@...</c> suffix.</summary>
    /// <param name="parameterNames">Test method parameter names; null marks a parameter excluded from the name.</param>
    /// <param name="values">Argument values of the current test, provided by a test framework adapter.</param>
    public static SnapshotTarget ForTest(string directory, string baseName, string?[] parameterNames, object?[]? values) =>
        new(directory, SnapshotNaming.Build(baseName, parameterNames, values));

    public string ExpectedPath => Path.Combine(Directory, Name + ".expected.txt");

    public string ReceivedPath => Path.Combine(Directory, Name + ".received.txt");
}
