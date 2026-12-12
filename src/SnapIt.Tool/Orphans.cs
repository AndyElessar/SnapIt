using System.Buffers;
using SnapIt.Internal;

namespace SnapIt.Tool;

/// <summary>
/// <c>snapit orphans</c> (design.md §11.6): the expected files that no snapshot of a tracked test
/// run used. It only judges files that the tracking files cover.
/// </summary>
internal static class Orphans
{
    private static readonly SearchValues<char> ExtensionChars =
        SearchValues.Create("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz");

    // Also hidden directories: on Linux and macOS that is every directory whose name starts with a dot
    private static readonly EnumerationOptions Everywhere =
        new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.None };

    /// <summary>What the tool knows about an expected file.</summary>
    private enum Kind
    {
        Used,
        OtherEnvironment,
        TestDidNotRun,
        Orphaned,
    }

    /// <param name="delete">Deletes the orphaned files that the tool can delete, instead of listing them.</param>
    /// <param name="strict">Stops for a record that is too old or missing, as <paramref name="delete"/> does.</param>
    /// <returns>True when an orphaned file is left on disk.</returns>
    public static bool Run(List<string> paths, bool delete, bool strict, TextWriter output, TextWriter error)
    {
        string deletesNothing = delete ? ", so --delete deletes nothing" : "";
        List<string> manifestPaths = FindManifests(paths);
        if (manifestPaths.Count == 0)
        {
            throw new TrackingDataException(
                "No tracking files found. Run the tests with --snapit-track (or SNAPIT_TRACK=1) first, " +
                "and give snapit a directory that contains the output directory of the test project.");
        }

        Tracked tracked = new();
        foreach (string path in manifestPaths)
        {
            try
            {
                tracked.Add(TrackingManifest.Read(File.ReadAllBytes(path)), File.GetLastWriteTimeUtc(path));
            }
            catch (InvalidDataException exception)
            {
                throw new TrackingDataException($"Cannot use '{path}': {exception.Message}");
            }

            if (!IsOlderThanTheTests(path))
            {
                continue;
            }

            // A test that was added after the tracked run is not in the record, so its expected file
            // looks orphaned. That is a wrong line in a list, but a lost file with --delete.
            if (delete || strict)
            {
                throw new TrackingDataException(
                    $"'{path}' is older than the test assembly next to it{deletesNothing}. Run all tests with --snapit-track again.");
            }

            error.WriteLine($"snapit: warning: '{path}' is older than the test assembly next to it. Run the tests with --snapit-track again.");
        }

        // A test can exist in one target framework only (#if). Without the record of that target
        // framework, its expected file looks orphaned.
        foreach ((string project, string missing) in tracked.MissingTargetFrameworks())
        {
            if (delete || strict)
            {
                throw new TrackingDataException(
                    $"'{project}' has no tracking file for {missing}{deletesNothing}. Run the tests of every target framework with --snapit-track.");
            }

            error.WriteLine($"snapit: warning: '{project}' has no tracking file for {missing}. Run the tests of every target framework with --snapit-track.");
        }

        int orphaned = 0, manual = 0, otherEnvironment = 0, testDidNotRun = 0, changed = 0;
        foreach (string file in tracked.ExpectedFiles())
        {
            switch (tracked.Classify(file))
            {
                // No record can know a file that is newer than every record of its directory: it can
                // be the expected file of a test that was added after the last tracked run
                case Kind.Orphaned when File.GetLastWriteTimeUtc(file) > tracked.NewestRecordFor(file):
                    changed++;
                    break;
                // The tool cannot know that such a file is a snapshot of these tests: a second test
                // project can share a directory outside the projects, and a directory that no
                // snapshot uses can hold the files of another tool
                case Kind.Orphaned when !tracked.CanDelete(file):
                    output.WriteLine("orphaned, delete manually: " + file);
                    manual++;
                    break;
                case Kind.Orphaned:
                    if (delete)
                    {
                        File.Delete(file);
                    }

                    output.WriteLine((delete ? "deleted: " : "orphaned: ") + file);
                    orphaned++;
                    break;
                case Kind.OtherEnvironment:
                    otherEnvironment++;
                    break;
                case Kind.TestDidNotRun:
                    testDidNotRun++;
                    break;
            }
        }

        output.WriteLine(
            orphaned + manual == 0 ? "No orphaned expected files."
            : delete ? $"Deleted expected files: {orphaned}"
            : $"Orphaned expected files: {orphaned + manual}");
        if (manual > 0)
        {
            output.WriteLine($"Orphaned expected files to delete manually: {manual}");
        }

        if (otherEnvironment > 0)
        {
            output.WriteLine($"Not checked, for another environment: {otherEnvironment}");
        }

        if (testDidNotRun > 0)
        {
            output.WriteLine($"Not checked, the test did not run: {testDidNotRun}");
        }

        if (changed > 0)
        {
            output.WriteLine($"Not checked, changed after the tracked run: {changed}");
        }

        return manual > 0 || (orphaned > 0 && !delete);
    }

    /// <summary>Every <c>snapit/tracked.json</c> under the paths, also in <c>bin/</c>, each one once.</summary>
    private static List<string> FindManifests(List<string> paths)
    {
        SortedSet<string> found = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            if (!Directory.Exists(path))
            {
                throw new UsageException($"'{path}' is not a directory.");
            }

            foreach (string file in Directory.EnumerateFiles(path, TrackingManifest.FileName, Everywhere))
            {
                if (Path.GetFileName(Path.GetDirectoryName(file)) == TrackingManifest.DirectoryName)
                {
                    found.Add(file);
                }
            }
        }

        return [.. found];
    }

    /// <summary>A build after the tracked run can add or remove tests, so the record no longer fits.</summary>
    private static bool IsOlderThanTheTests(string manifestPath)
    {
        string? outputDirectory = Path.GetDirectoryName(Path.GetDirectoryName(manifestPath));
        if (outputDirectory is null)
        {
            return false;
        }

        DateTime written = File.GetLastWriteTimeUtc(manifestPath);
        return Directory.EnumerateFiles(outputDirectory)
            .Where(static file => Path.GetExtension(file).ToLowerInvariant() is ".dll" or ".exe")
            .Any(file => File.GetLastWriteTimeUtc(file) > written);
    }

    /// <summary>The tracking files of every test process, as one.</summary>
    private sealed class Tracked
    {
        // All paths and names ignore case on every OS, as the name registry of the core does
        private readonly HashSet<string> _projects = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<TrackedSnapshot>> _snapshots = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, HashSet<string>> _callSites = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(DateTime Written, List<string> Projects, HashSet<string> Directories)> _records = [];
        private readonly List<(DateTime Written, TrackedProject Project)> _builds = [];

        /// <param name="written">When the test process wrote the record.</param>
        public void Add(TrackingManifest manifest, DateTime written)
        {
            _records.Add((
                written,
                [.. manifest.Projects.Select(static project => Normalize(project.Directory))],
                new HashSet<string>(
                    manifest.Snapshots.Select(static s => Normalize(s.Directory)).Concat(manifest.CallSites.Select(static c => Normalize(c.Directory))),
                    StringComparer.OrdinalIgnoreCase)));

            foreach (TrackedProject project in manifest.Projects)
            {
                _projects.Add(Normalize(project.Directory));
                _builds.Add((written, project with { Directory = Normalize(project.Directory) }));
            }

            foreach (TrackedSnapshot snapshot in manifest.Snapshots)
            {
                In(_snapshots, Normalize(snapshot.Directory)).Add(snapshot);
            }

            foreach (TrackedCallSite callSite in manifest.CallSites)
            {
                string directory = Normalize(callSite.Directory);
                if (!_callSites.TryGetValue(directory, out HashSet<string>? names))
                {
                    _callSites[directory] = names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }

                names.Add(callSite.Name);
            }
        }

        /// <summary>
        /// Each project that has a record of some of its target frameworks only, with the ones that
        /// are missing. The newest record of a project says which ones it has now: an old record can
        /// name a target framework that the project no longer has. A record without target
        /// frameworks (not an MSBuild build) asks for none.
        /// </summary>
        public IEnumerable<(string Project, string Missing)> MissingTargetFrameworks()
        {
            foreach (IGrouping<string, (DateTime Written, TrackedProject Project)> builds in
                _builds.GroupBy(static build => build.Project.Directory, StringComparer.OrdinalIgnoreCase))
            {
                IEnumerable<string> missing = builds
                    .MaxBy(static build => build.Written).Project.TargetFrameworks
                    .Except(builds.Select(static build => build.Project.TargetFramework), StringComparer.OrdinalIgnoreCase)
                    .Order(StringComparer.OrdinalIgnoreCase);
                if (missing.Any())
                {
                    yield return (builds.Key, string.Join(", ", missing));
                }
            }
        }

        /// <summary>
        /// The file is in a project directory with a record, and a call or a snapshot of a record uses
        /// its directory.
        /// </summary>
        public bool CanDelete(string file)
        {
            string directory = Normalize(Path.GetDirectoryName(file)!);
            return (_snapshots.ContainsKey(directory) || _callSites.ContainsKey(directory))
                && _projects.Any(project => IsInside(directory, project));
        }

        /// <summary>
        /// The expected files of every project directory, except in <c>bin/</c> and <c>obj/</c>, and of
        /// every snapshot directory of a record, also outside the projects. In the order of their paths.
        /// </summary>
        public SortedSet<string> ExpectedFiles()
        {
            SortedSet<string> files = new(StringComparer.OrdinalIgnoreCase);
            foreach (string project in _projects)
            {
                Search(project, files, _projects);
            }

            // Most of them are in a project directory and are found again; the set keeps each file once
            foreach (string directory in _snapshots.Keys.Concat(_callSites.Keys))
            {
                Search(directory, files, projects: null);
            }

            return files;
        }

        /// <summary>
        /// When the last test process that knows the directory of the file wrote its record: one whose
        /// project directory holds the file, or one that names the directory.
        /// </summary>
        public DateTime NewestRecordFor(string file)
        {
            string directory = Normalize(Path.GetDirectoryName(file)!);
            return _records
                .Where(record => record.Directories.Contains(directory) || record.Projects.Any(project => IsInside(directory, project)))
                .Select(static record => record.Written)
                .DefaultIfEmpty(DateTime.MinValue)
                .Max();
        }

        public Kind Classify(string file)
        {
            string directory = Normalize(Path.GetDirectoryName(file)!);
            string extension = Path.GetExtension(file);
            string name = Path.GetFileName(file)[..^(".expected".Length + extension.Length)];

            List<TrackedSnapshot> snapshots = _snapshots.GetValueOrDefault(directory) ?? [];
            if (snapshots.Any(s => Same(s.Name, name) && Same(s.Extension, extension)))
            {
                return Kind.Used;
            }

            if (snapshots.Any(s => Same(s.Extension, extension) && IsOtherEnvironment(s, name)))
            {
                return Kind.OtherEnvironment;
            }

            // A call that exists but did not run can still use the file
            HashSet<string> callSites = _callSites.GetValueOrDefault(directory) ?? [];
            HashSet<string> ran = CallSitesThatRan(callSites, snapshots);
            return callSites.Any(site => StartsWithName(name, site) && !ran.Contains(site)) ? Kind.TestDidNotRun : Kind.Orphaned;
        }

        /// <summary>
        /// Each snapshot belongs to the longest call site that its name starts with. So a snapshot of
        /// <c>A.B@first</c> does not say that the call <c>A.B</c> ran.
        /// </summary>
        private static HashSet<string> CallSitesThatRan(HashSet<string> callSites, List<TrackedSnapshot> snapshots)
        {
            HashSet<string> ran = new(StringComparer.OrdinalIgnoreCase);
            foreach (TrackedSnapshot snapshot in snapshots)
            {
                string? longest = callSites.Where(site => StartsWithName(snapshot.Name, site)).MaxBy(static site => site.Length);
                if (longest is not null)
                {
                    ran.Add(longest);
                }
            }

            return ran;
        }

        private static List<TrackedSnapshot> In(Dictionary<string, List<TrackedSnapshot>> snapshots, string directory)
        {
            if (!snapshots.TryGetValue(directory, out List<TrackedSnapshot>? list))
            {
                snapshots[directory] = list = [];
            }

            return list;
        }
    }

    /// <summary>The name is the start itself, or the start and then a parameter part or a <c>Per...</c> part.</summary>
    private static bool StartsWithName(string name, string start) =>
        name.StartsWith(start, StringComparison.OrdinalIgnoreCase)
        && (name.Length == start.Length || name[start.Length] is '@' or '.');

    /// <summary>
    /// The file has the name of the snapshot with other values for its <c>Per...</c> parts
    /// (design.md §7.4): <c>{name}.{TargetFramework}.{os}.{architecture}</c>.
    /// </summary>
    private static bool IsOtherEnvironment(TrackedSnapshot snapshot, string name)
    {
        bool hasParts = snapshot.PerTargetFramework || snapshot.PerOperatingSystem || snapshot.PerArchitecture;
        if (!hasParts || !name.StartsWith(snapshot.BaseName + ".", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] parts = name[(snapshot.BaseName.Length + 1)..].Split('.');
        int count = parts.Length;
        if (snapshot.PerArchitecture && (count == 0 || !IsLettersAndDigits(parts[--count])))
        {
            return false;
        }

        if (snapshot.PerOperatingSystem && (count == 0 || parts[--count].ToLowerInvariant() is not ("windows" or "linux" or "macos")))
        {
            return false;
        }

        // A target framework has dots of its own: net10.0, net10.0-windows
        return snapshot.PerTargetFramework
            ? count > 0 && parts[0].StartsWith("net", StringComparison.OrdinalIgnoreCase) && !parts.Take(count).Any(static part => part.Contains('@'))
            : count == 0;
    }

    private static bool IsLettersAndDigits(string text) =>
        text.Length > 0 && !text.AsSpan().ContainsAnyExcept(ExtensionChars);

    /// <param name="projects">
    /// The project directories with a record, to search the subdirectories too; null for the one
    /// directory only. A subdirectory with a project file that has no record is another test
    /// project, and the tool does not judge it.
    /// </param>
    private static void Search(string directory, SortedSet<string> files, HashSet<string>? projects)
    {
        if (!Directory.Exists(directory))
        {
            return;   // For example the temp directory of a test that is gone
        }

        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (IsExpectedFile(file))
            {
                files.Add(file);
            }
        }

        if (projects is null)
        {
            return;
        }

        foreach (string subdirectory in Directory.EnumerateDirectories(directory))
        {
            string name = Path.GetFileName(subdirectory);
            bool isOutput = name.Equals("bin", StringComparison.OrdinalIgnoreCase) || name.Equals("obj", StringComparison.OrdinalIgnoreCase);
            bool isOtherProject = !projects.Contains(Normalize(subdirectory)) && Directory.EnumerateFiles(subdirectory, "*.*proj").Any();
            if (!isOutput && !isOtherProject)
            {
                Search(subdirectory, files, projects);
            }
        }
    }

    /// <summary><c>{name}.expected.{extension}</c>, where the extension is letters and digits.</summary>
    private static bool IsExpectedFile(string path)
    {
        string extension = Path.GetExtension(path);
        string stem = Path.GetFileNameWithoutExtension(path);
        return extension.Length > 1
            && IsLettersAndDigits(extension[1..])
            && stem.Length > ".expected".Length
            && stem.EndsWith(".expected", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsInside(string directory, string project) =>
        Same(directory, project) || directory.StartsWith(project + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static bool Same(string x, string y) => x.Equals(y, StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string directory) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
}

/// <summary>The tracking files are missing or cannot be used; the tool then judges nothing.</summary>
internal sealed class TrackingDataException(string message) : Exception(message);
