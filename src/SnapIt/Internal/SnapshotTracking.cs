using System.Collections.Concurrent;
using System.ComponentModel;

namespace SnapIt.Internal;

/// <summary>
/// Records the snapshots that a test run uses, for <c>snapit orphans</c> (design.md §8): the
/// <c>--snapit-track</c> option or the <c>SNAPIT_TRACK</c> environment variable. The process writes
/// the record when it ends. Without the switch, a snapshot only pays for one check.
/// </summary>
/// <remarks>Used by generated code. Not intended to be called by users directly.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class SnapshotTracking
{
    // Ignoring case on every OS, as the name registry does
    private static readonly ConcurrentDictionary<string, TrackedSnapshot> Used = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentQueue<(TrackedProject Project, Func<(string Directory, string Name)[]> CallSites)> Projects = new();
    private static int _state;   // 0 off, 1 on

    static SnapshotTracking()
    {
        if (SnapshotAcceptance.IsTrueValue(Environment.GetEnvironmentVariable("SNAPIT_TRACK")))
        {
            Enable();
        }
    }

    /// <summary>Called by the generated testing platform hook when <c>--snapit-track</c> is given.</summary>
    public static void Enable() => Start(writeAtExit: true);

    /// <summary>
    /// Called by a module initializer in generated code. The call sites are only built when the
    /// process writes the record, so a run without the switch pays for one delegate.
    /// </summary>
    /// <param name="projectDirectory">The MSBuild <c>ProjectDir</c>; empty when unknown.</param>
    /// <param name="targetFramework">The MSBuild <c>TargetFramework</c> of this build; empty when unknown.</param>
    /// <param name="targetFrameworks">The target frameworks of the project, separated by commas (see <c>build/SnapIt.targets</c>); empty for one target framework.</param>
    /// <param name="callSites">The snapshot directory and the start of the file name of each <c>Snap</c> call.</param>
    public static void RegisterCallSites(
        string projectDirectory, string targetFramework, string targetFrameworks, Func<(string Directory, string Name)[]> callSites)
    {
        string[] all = targetFrameworks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (all.Length == 0 && targetFramework.Length > 0)
        {
            all = [targetFramework];
        }

        Projects.Enqueue((new TrackedProject(projectDirectory, targetFramework, all), callSites));
    }

    /// <param name="writeAtExit">False in tests of SnapIt itself, which read <see cref="Manifest"/>.</param>
    internal static void Start(bool writeAtExit)
    {
        if (Interlocked.Exchange(ref _state, 1) == 0 && writeAtExit)
        {
            // One path for every test platform, also VSTest and NativeAOT
            AppDomain.CurrentDomain.ProcessExit += static (_, _) => WriteAtExit();
        }
    }

    /// <summary>Called for every snapshot that runs.</summary>
    internal static void Record(SnapshotTarget target)
    {
        if (Volatile.Read(ref _state) == 0)
        {
            return;
        }

        string directory = Path.GetFullPath(target.Directory);
        Used.TryAdd(
            Path.Combine(directory, target.Name + target.Extension),
            new TrackedSnapshot(
                directory,
                target.Name,
                target.BaseName + target.Suffix,
                target.Extension,
                target.Variants.HasFlag(SnapshotVariants.TargetFramework),
                target.Variants.HasFlag(SnapshotVariants.OperatingSystem),
                target.Variants.HasFlag(SnapshotVariants.Architecture)));
    }

    /// <summary>What this process used so far, in a stable order.</summary>
    internal static TrackingManifest Manifest()
    {
        List<TrackedProject> projects = [];
        List<TrackedCallSite> callSites = [];
        foreach ((TrackedProject project, Func<(string Directory, string Name)[]> build) in Projects)
        {
            if (project.Directory.Length > 0)
            {
                projects.Add(project with { Directory = Path.GetFullPath(project.Directory) });
            }

            foreach ((string directory, string name) in build())
            {
                callSites.Add(new TrackedCallSite(Path.GetFullPath(directory), name));
            }
        }

        return new TrackingManifest(
            projects,
            callSites,
            // ToArray is the atomic copy: a snapshot can still run while the process ends
            [.. Used.ToArray().OrderBy(static pair => pair.Key, StringComparer.Ordinal).Select(static pair => pair.Value)]);
    }

    /// <summary>Writes a temp file and moves it, so the tool never reads half a file.</summary>
    internal static void Write(string directory)
    {
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (FileStream stream = File.Create(temp))
            {
                Manifest().Write(stream);
            }

            File.Move(temp, Path.Combine(directory, TrackingManifest.FileName), overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    private static void WriteAtExit()
    {
        // A process that ran no snapshot keeps the record that is there. A test host controller
        // (--coverage, for example) loads the tests too and ends after the process that ran them.
        if (Used.IsEmpty)
        {
            return;
        }

        try
        {
            Write(Path.Combine(AppContext.BaseDirectory, TrackingManifest.DirectoryName));
        }
        catch (Exception exception)
        {
            // Every exception: one that leaves this handler would change the exit code of the tests.
            // A missing record only makes snapit orphans stop
            Console.Error.WriteLine("SnapIt: could not write the tracking file: " + exception.Message);
        }
    }
}
