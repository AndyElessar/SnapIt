namespace SnapIt;

/// <summary>
/// Snapshot options for one test class or one method (design.md §7.2). The options stack: the
/// directory of <see cref="SnapItGlobalOptionsAttribute"/>, then of each class from the outermost to
/// the innermost, then of the method.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class SnapItOptionsAttribute : Attribute
{
    /// <summary>
    /// Directory for the snapshot files of this class or method. A relative path is appended to the
    /// directory of the level outside it; the outermost level is the global option's directory or,
    /// without one, the directory of the test class source file. An absolute path replaces the levels
    /// outside it. The directory is created when it does not exist.
    /// </summary>
    public string? Directory { get; set; }

    /// <summary>
    /// True gives each target framework of the test project its own snapshot files: the target
    /// framework is added to the file name (<c>MyTests.Summary.net10.0.expected.txt</c>). When set, it
    /// replaces the value of the levels outside it: the innermost level that sets it decides.
    /// </summary>
    public bool PerTargetFramework { get; set; }

    /// <summary>
    /// True gives each operating system that runs the tests its own snapshot files: its name
    /// is added to the file name (<c>MyTests.Summary.windows.expected.txt</c>).
    /// When set, it replaces the value of the levels outside it.
    /// </summary>
    public bool PerOperatingSystem { get; set; }

    /// <summary>
    /// True gives each CPU architecture that runs the tests its own snapshot files: its name
    /// is added to the file name (<c>MyTests.Summary.x64.expected.txt</c>).
    /// When set, it replaces the value of the levels outside it.
    /// </summary>
    public bool PerArchitecture { get; set; }
}
