namespace SnapIt;

/// <summary>Snapshot options for one test class (design.md §7.2). Takes precedence over <see cref="SnapItGlobalOptionsAttribute"/>.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SnapItOptionsAttribute : Attribute
{
    /// <summary>
    /// Directory for the snapshot files of this class. A relative path is based on the directory of the
    /// test class source file. The directory is created when it does not exist.
    /// </summary>
    public string? Directory { get; set; }
}
