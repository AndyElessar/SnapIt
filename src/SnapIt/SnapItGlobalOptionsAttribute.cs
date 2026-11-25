namespace SnapIt;

/// <summary>Snapshot options for the whole test project (design.md §7.2).</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class SnapItGlobalOptionsAttribute : Attribute
{
    /// <summary>
    /// Root directory for snapshot files. A relative path is based on the project directory. Inside it,
    /// snapshots keep the test class file's path relative to the project. Directories are created when
    /// they do not exist.
    /// </summary>
    public string? Directory { get; set; }
}
