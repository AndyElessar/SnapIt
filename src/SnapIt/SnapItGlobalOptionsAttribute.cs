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

    /// <summary>
    /// True gives each target framework of the test project its own snapshot files: the target
    /// framework is added to the file name (<c>MyTests.Summary.net10.0.expected.txt</c>). The default
    /// is one file for all target frameworks. <see cref="SnapItOptionsAttribute.PerTargetFramework"/>
    /// on a class or method replaces this value.
    /// </summary>
    public bool PerTargetFramework { get; set; }
}
