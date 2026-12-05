using System.ComponentModel;

namespace SnapIt.Internal;

/// <summary>Resolves the snapshot directory from the directory options (design.md §7.2).</summary>
/// <remarks>Used by generated code. Not intended to be called by users directly.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class SnapshotDirectory
{
    /// <param name="sourceDirectory">Directory of the test class source file.</param>
    /// <param name="projectDirectory">Project directory.</param>
    /// <param name="globalDirectory"><see cref="SnapItGlobalOptionsAttribute.Directory"/>, or null.</param>
    /// <param name="localDirectories">
    /// Each <see cref="SnapItOptionsAttribute.Directory"/> that applies, from the outermost class to
    /// the method. Each is appended to the path before it; an absolute one replaces that path.
    /// </param>
    public static string Resolve(
        string sourceDirectory, string projectDirectory, string? globalDirectory, params ReadOnlySpan<string> localDirectories)
    {
        string directory = sourceDirectory;
        if (globalDirectory is not null)
        {
            // Keep the class file's location inside the project; files outside the project go to the root
            string relative = Path.GetRelativePath(projectDirectory, sourceDirectory);
            if (relative == "." || IsOutside(relative))
            {
                relative = "";
            }

            directory = Path.Combine(projectDirectory, globalDirectory, relative);
        }

        foreach (string local in localDirectories)
        {
            directory = Path.Combine(directory, local);
        }

        return Path.GetFullPath(directory);
    }

    /// <summary>
    /// True when a relative path leaves its base directory. A folder whose name only starts with ".."
    /// (for example "..data") is still inside.
    /// </summary>
    private static bool IsOutside(string relative) =>
        Path.IsPathRooted(relative)
        || relative == ".."
        || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
}
