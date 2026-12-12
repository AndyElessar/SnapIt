using SnapIt.Internal;

namespace SnapIt.Tool.Tests;

/// <summary><c>snapit orphans</c> (design.md §11.6).</summary>
public class OrphansTests
{
    private readonly string _directory = Directory.CreateTempSubdirectory("snapit-tool-").FullName;

    [After(Test)]
    public void DeleteDirectory() => Directory.Delete(_directory, recursive: true);

    private string Project => Path.Combine(_directory, "Tests");

    private string OutputDirectory => Path.Combine(Project, "bin", "Debug", "net10.0");

    /// <summary>Full path of a file or directory in the test project.</summary>
    private string At(params string[] parts) => Path.Combine([Project, .. parts]);

    private string Expected(params string[] parts)
    {
        string path = At(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "content");
        return path;
    }

    /// <summary>A snapshot in the project directory that the tracked run used.</summary>
    private TrackedSnapshot Used(string name, string? baseName = null, string extension = ".txt", bool tfm = false, bool os = false, bool architecture = false) =>
        new(Project, name, baseName ?? name, extension, tfm, os, architecture);

    private TrackedCallSite CallSite(string name) => new(Project, name);

    /// <param name="targetFrameworks">Every target framework of the project; null for the one of this record.</param>
    private string Track(
        TrackedCallSite[] callSites,
        TrackedSnapshot[] snapshots,
        string? outputDirectory = null,
        string targetFramework = "net10.0",
        string[]? targetFrameworks = null)
    {
        string path = Path.Combine(outputDirectory ?? OutputDirectory, "snapit", "tracked.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (FileStream stream = File.Create(path))
        {
            TrackedProject project = new(Project + Path.DirectorySeparatorChar, targetFramework, targetFrameworks ?? [targetFramework]);
            new TrackingManifest([project], callSites, snapshots).Write(stream);
        }

        // A test run writes its record after the expected files exist; the tests here write it first
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        return path;
    }

    private (int ExitCode, string Output, string Error) Run(params string[] args)
    {
        StringWriter output = new() { NewLine = "\n" };
        StringWriter error = new() { NewLine = "\n" };
        int exitCode = App.Run(["orphans", .. args], output, error, color: false, _directory);
        return (exitCode, output.ToString(), error.ToString());
    }

    // ----- Tracking files -----

    [Test]
    public async Task NoTrackingFile_IsAnError_AndJudgesNothing()
    {
        Expected("A.Old.expected.txt");

        (int exitCode, string output, string error) = Run();

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(output).IsEmpty();
        await Assert.That(error).StartsWith("snapit: No tracking files found. Run the tests with --snapit-track");
    }

    [Test]
    public async Task ATrackingFileOfAnotherVersion_IsAnError()
    {
        string path = Path.Combine(OutputDirectory, "snapit", "tracked.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "version": 99 }""");

        (int exitCode, string output, string error) = Run();

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(output).IsEmpty();
        await Assert.That(error).IsEqualTo(
            $"snapit: Cannot use '{path}': it has version 99, and this tool reads version 1. Use the same version of SnapIt and SnapIt.Tool.\n");
    }

    [Test]
    public async Task ATrackingFileOlderThanTheTestAssembly_GivesAWarning_AndIsStillUsed()
    {
        string path = Track([CallSite("A.Test")], [Used("A.Test")]);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
        File.WriteAllText(Path.Combine(OutputDirectory, "Tests.dll"), "");
        Expected("A.Test.expected.txt");

        (int exitCode, string output, string error) = Run();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No orphaned expected files.\n");
        await Assert.That(error).IsEqualTo(
            $"snapit: warning: '{path}' is older than the test assembly next to it. Run the tests with --snapit-track again.\n");
    }

    [Test]
    public async Task AFileNamedTrackedJson_OutsideASnapitDirectory_IsNotATrackingFile()
    {
        Directory.CreateDirectory(At("data"));
        File.WriteAllText(At("data", "tracked.json"), "{}");

        (int exitCode, _, string error) = Run();

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error).StartsWith("snapit: No tracking files found.");
    }

    [Test]
    public async Task AFilter_IsAUsageError()
    {
        (int exitCode, _, string error) = Run("--filter", "A.*");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error).StartsWith("snapit: orphans has no --filter.\n");
    }

    [Test]
    public async Task APathThatIsNotADirectory_IsAUsageError()
    {
        (int exitCode, _, string error) = Run("missing");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error).StartsWith($"snapit: '{Path.Combine(_directory, "missing")}' is not a directory.\n");
    }

    // ----- What is an orphaned file -----

    [Test]
    public async Task EveryFileIsUsed_NoOrphans()
    {
        Track([CallSite("A.Test")], [Used("A.Test"), Used("A.Json", extension: ".json")]);
        Expected("A.Test.expected.txt");
        Expected("A.Json.expected.json");

        (int exitCode, string output, string error) = Run();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No orphaned expected files.\n");
        await Assert.That(error).IsEmpty();
    }

    [Test]
    public async Task AFileOfATestThatIsGone_IsOrphaned_AlsoInASubdirectory()
    {
        Track([CallSite("A.Test")], [Used("A.Test")]);
        Expected("A.Test.expected.txt");
        string renamed = Expected("A.OldName.expected.txt");
        string moved = Expected("Old", "B.Test.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"orphaned: {renamed}\norphaned, delete manually: {moved}\nOrphaned expected files: 2\nOrphaned expected files to delete manually: 1\n");
    }

    [Test]
    public async Task ACaseOfATestThatRan_WithoutASnapshot_IsOrphaned()
    {
        Track([CallSite("A.Discount")], [Used("A.Discount@level=gold")]);
        Expected("A.Discount@level=gold.expected.txt");
        string old = Expected("A.Discount@level=bronze.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).StartsWith($"orphaned: {old}\n");
    }

    [Test]
    public async Task AFileOfATestThatDidNotRun_IsNotChecked()
    {
        Track([CallSite("A.Test"), CallSite("A.Skipped"), CallSite("A.Cases@after")], [Used("A.Test")]);
        Expected("A.Test.expected.txt");
        Expected("A.Skipped.expected.txt");
        Expected("A.Skipped@p1=x.linux.expected.txt");
        Expected("A.Cases@after.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No orphaned expected files.\nNot checked, the test did not run: 3\n");
    }

    [Test]
    public async Task ASnapshotOfALongerCallSite_DoesNotShowThatTheShorterOneRan()
    {
        Track(
            [CallSite("A.B"), CallSite("A.B@first"), CallSite("Report"), CallSite("Report.Summary")],
            [Used("A.B@first"), Used("Report.Summary")]);
        Expected("A.B@first.expected.txt");
        Expected("Report.Summary.expected.txt");
        Expected("A.B.expected.txt");
        Expected("A.B@p1=x.expected.txt");
        Expected("Report.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No orphaned expected files.\nNot checked, the test did not run: 3\n");
    }

    [Test]
    public async Task ACallSiteThatDidNotRun_AlsoCoversALongerNameOfATestThatIsGone()
    {
        Track([CallSite("A.B")], []);
        Expected("A.B.C.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No orphaned expected files.\nNot checked, the test did not run: 1\n");
    }

    [Test]
    public async Task ANameThatOnlyStartsLikeACallSite_IsOrphaned()
    {
        Track([CallSite("A.Skip")], []);
        string other = Expected("A.Skipped.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).StartsWith($"orphaned: {other}\n");
    }

    [Test]
    public async Task TheSameNameWithAnotherExtension_IsOrphaned()
    {
        Track([CallSite("A.Test")], [Used("A.Test", extension: ".json")]);
        Expected("A.Test.expected.json");
        string old = Expected("A.Test.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).StartsWith($"orphaned: {old}\n");
    }

    [Test]
    public async Task NamesAndPaths_IgnoreCase()
    {
        Track([CallSite("A.Test")], [Used("a.test") with { Directory = Project.ToUpperInvariant() }]);
        Expected("A.Test.expected.TXT");

        (int exitCode, _, _) = Run();

        await Assert.That(exitCode).IsEqualTo(0);
    }

    // ----- Other environments -----

    [Test]
    public async Task FilesWithOtherValuesForThePerParts_AreNotChecked()
    {
        Track(
            [CallSite("A.Os"), CallSite("A.All"), CallSite("A.Framework")],
            [
                Used("A.Os.windows", "A.Os", os: true),
                Used("A.All.net10.0.windows.x64", "A.All", tfm: true, os: true, architecture: true),
                Used("A.Framework.net10.0", "A.Framework", tfm: true),
            ]);
        Expected("A.Os.windows.expected.txt");
        Expected("A.Os.linux.expected.txt");
        Expected("A.All.net10.0.windows.x64.expected.txt");
        Expected("A.All.net11.0.macos.arm64.expected.txt");
        Expected("A.Framework.net10.0.expected.txt");
        Expected("A.Framework.net10.0-windows.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No orphaned expected files.\nNot checked, for another environment: 3\n");
    }

    [Test]
    public async Task ThePerParts_ComeAfterAParameterValueWithDots_AndIgnoreCase()
    {
        Track(
            [CallSite("A.B")],
            [Used("A.B@v=1.5.windows", "A.B@v=1.5", os: true), Used("A.F@v=1.5.net10.0", "A.F@v=1.5", tfm: true)]);
        Expected("A.B@v=1.5.windows.expected.txt");
        Expected("A.B@v=1.5.LINUX.expected.txt");
        Expected("A.F@v=1.5.net10.0.expected.txt");
        Expected("A.F@v=1.5.NET11.0.expected.txt");
        string otherValue = Expected("A.B@v=1.linux.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"orphaned: {otherValue}\nOrphaned expected files: 1\nNot checked, for another environment: 2\n");
    }

    [Test]
    public async Task AfterAPerOptionIsRemovedOrAdded_TheOldFilesAreOrphaned()
    {
        Track(
            [CallSite("A.Removed"), CallSite("A.Added")],
            [Used("A.Removed"), Used("A.Added.windows", "A.Added", os: true)]);
        Expected("A.Removed.expected.txt");
        Expected("A.Added.windows.expected.txt");
        string removed = Expected("A.Removed.linux.expected.txt");
        string added = Expected("A.Added.expected.txt");
        string notAnOs = Expected("A.Added.solaris.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"orphaned: {added}\norphaned: {notAnOs}\norphaned: {removed}\nOrphaned expected files: 3\n");
    }

    // ----- Where the tool looks -----

    [Test]
    public async Task SeveralTrackingFiles_AreUsedTogether()
    {
        Track([CallSite("A.Framework")], [Used("A.Framework.net10.0", "A.Framework", tfm: true), Used("A.First")]);
        Track(
            [CallSite("A.Framework")],
            [Used("A.Framework.net11.0", "A.Framework", tfm: true), Used("A.Second")],
            Path.Combine(Project, "bin", "Debug", "net11.0"));
        Expected("A.Framework.net10.0.expected.txt");
        Expected("A.Framework.net11.0.expected.txt");
        Expected("A.First.expected.txt");
        Expected("A.Second.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No orphaned expected files.\n");
    }

    [Test]
    public async Task FilesInBinAndObj_AndFilesThatAreNotExpectedFiles_AreIgnored()
    {
        Track([], []);
        Expected("bin", "A.Copy.expected.txt");
        Expected("obj", "A.Copy.expected.txt");
        Expected("A.Test.received.txt");
        Expected("notes.txt");
        Expected(".expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No orphaned expected files.\n");
    }

    [Test]
    public async Task ASnapshotDirectoryOutsideTheProject_IsChecked_ButNotItsSubdirectories()
    {
        string shared = Path.Combine(_directory, "Shared");
        Track([], [Used("A.Test") with { Directory = shared }]);
        Directory.CreateDirectory(Path.Combine(shared, "Sub"));
        File.WriteAllText(Path.Combine(shared, "A.Test.expected.txt"), "");
        File.WriteAllText(Path.Combine(shared, "A.Old.expected.txt"), "");
        File.WriteAllText(Path.Combine(shared, "Sub", "B.Other.expected.txt"), "");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"orphaned, delete manually: {Path.Combine(shared, "A.Old.expected.txt")}\nOrphaned expected files: 1\nOrphaned expected files to delete manually: 1\n");
    }

    [Test]
    public async Task ADirectoryThatOnlyACallSiteNames_IsCheckedToo()
    {
        string shared = Path.Combine(_directory, "Shared");
        Track([new TrackedCallSite(shared, "A.Test")], []);
        Directory.CreateDirectory(shared);
        File.WriteAllText(Path.Combine(shared, "A.Test.expected.txt"), "");
        File.WriteAllText(Path.Combine(shared, "A.Old.expected.txt"), "");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"orphaned, delete manually: {Path.Combine(shared, "A.Old.expected.txt")}\nOrphaned expected files: 1\n" +
            "Orphaned expected files to delete manually: 1\nNot checked, the test did not run: 1\n");
    }

    [Test]
    public async Task SeveralPaths_GiveTheTrackingFilesOfAllOfThem_EachOnce()
    {
        Track([CallSite("A.Test")], [Used("A.Test")]);
        Expected("A.Test.expected.txt");
        string old = Expected("A.Old.expected.txt");

        (int exitCode, string output, _) = Run(Project, OutputDirectory, _directory);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo($"orphaned: {old}\nOrphaned expected files: 1\n");
    }

    [Test]
    public async Task AProjectInsideTheProjectDirectory_WithoutATrackingFile_IsNotJudged()
    {
        Track([CallSite("A.Test")], [Used("A.Test")]);
        Expected("A.Test.expected.txt");
        Expected("Nested", "Nested.csproj");
        Expected("Nested", "N.Test.expected.txt");
        Expected("Nested", "Sub", "N.Other.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No orphaned expected files.\n");
    }

    [Test]
    public async Task AProjectWithoutATrackingFile_IsNotJudged()
    {
        Track([CallSite("A.Test")], [Used("A.Test")]);
        Expected("A.Test.expected.txt");
        string other = Path.Combine(_directory, "OtherTests");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "B.Test.expected.txt"), "");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No orphaned expected files.\n");
    }

    // ----- --delete -----

    [Test]
    public async Task Delete_DeletesOnlyTheOrphanedFiles_InADirectoryThatASnapshotUses()
    {
        Track(
            [CallSite("A.Test"), CallSite("A.Skipped"), CallSite("A.Os")],
            [Used("A.Test"), Used("A.Os.windows", "A.Os", os: true)]);
        string used = Expected("A.Test.expected.txt");
        string skipped = Expected("A.Skipped.expected.txt");
        string current = Expected("A.Os.windows.expected.txt");
        string otherEnvironment = Expected("A.Os.linux.expected.txt");
        string received = Expected("A.Old.received.txt");
        string old = Expected("A.Old.expected.txt");
        string moved = Expected("Old", "B.Test.expected.json");

        (int exitCode, string output, string error) = Run("--delete");

        // A file is left, so the exit code is 1
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(error).IsEmpty();
        await Assert.That(output).IsEqualTo(
            $"deleted: {old}\norphaned, delete manually: {moved}\nDeleted expected files: 1\n" +
            "Orphaned expected files to delete manually: 1\n" +
            "Not checked, for another environment: 1\nNot checked, the test did not run: 1\n");
        await Assert.That(File.Exists(old)).IsFalse();
        foreach (string kept in (string[])[used, skipped, current, otherEnvironment, received, moved])
        {
            await Assert.That(File.Exists(kept)).IsTrue();
        }
    }

    [Test]
    public async Task Delete_NeverDeletesOutsideTheProjectDirectories()
    {
        // Another test project without a record can put its snapshots in the same directory
        string shared = Path.Combine(_directory, "Shared");
        Track([], [Used("A.Test") with { Directory = shared }]);
        Directory.CreateDirectory(shared);
        File.WriteAllText(Path.Combine(shared, "A.Test.expected.txt"), "");
        string other = Path.Combine(shared, "B.Test.expected.txt");
        File.WriteAllText(other, "");
        File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddDays(-1));

        (int exitCode, string output, _) = Run("--delete");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"orphaned, delete manually: {other}\nDeleted expected files: 0\nOrphaned expected files to delete manually: 1\n");
        await Assert.That(File.Exists(other)).IsTrue();
    }

    [Test]
    public async Task Delete_ThatDeletesEveryOrphanedFile_GivesExitCode0()
    {
        Track([CallSite("A.Test")], [Used("A.Test")]);
        Expected("A.Test.expected.txt");
        string old = Expected("A.Old.expected.txt");
        Directory.CreateDirectory(At("Empty"));

        (int exitCode, string output, _) = Run("--delete");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo($"deleted: {old}\nDeleted expected files: 1\n");
        await Assert.That(Directory.Exists(At("Empty"))).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AProjectWithoutTheRecordOfATargetFramework_GivesAWarning_AndStopsDelete(bool delete)
    {
        // A test in #if NET11_0_OR_GREATER is only in the record of net11.0
        Track([CallSite("A.Test")], [Used("A.Test")], targetFrameworks: ["net10.0", "net11.0", "net12.0"]);
        Expected("A.Test.expected.txt");
        string onlyInNet11 = Expected("A.OnlyInNet11.expected.txt");

        (int exitCode, string output, string error) = delete ? Run("--delete") : Run();

        string missing = $"'{Project}' has no tracking file for net11.0, net12.0";
        await Assert.That(exitCode).IsEqualTo(delete ? 2 : 1);
        await Assert.That(error).IsEqualTo(delete
            ? $"snapit: {missing}, so --delete deletes nothing. Run the tests of every target framework with --snapit-track.\n"
            : $"snapit: warning: {missing}. Run the tests of every target framework with --snapit-track.\n");
        await Assert.That(output).IsEqualTo(delete ? "" : $"orphaned: {onlyInNet11}\nOrphaned expected files: 1\n");
        await Assert.That(File.Exists(onlyInNet11)).IsTrue();
    }

    [Test]
    public async Task TheNewestRecordOfAProject_SaysWhichTargetFrameworksItHas()
    {
        // The project lost net11.0. The old Release record still names it, next to an assembly that was not built again
        string old = Track(
            [CallSite("A.Test")], [Used("A.Test")], Path.Combine(Project, "bin", "Release", "net10.0"), targetFrameworks: ["net10.0", "net11.0"]);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30));
        Track([CallSite("A.Test")], [Used("A.Test")]);
        Expected("A.Test.expected.txt");

        (int exitCode, string output, string error) = Run("--delete");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(error).IsEmpty();
        await Assert.That(output).IsEqualTo("No orphaned expected files.\n");
    }

    [Test]
    public async Task Delete_AlsoDeletesInADirectoryThatOnlyACallSiteNames()
    {
        Track([CallSite("A.Test"), new TrackedCallSite(At("Sub"), "B.Skipped")], [Used("A.Test")]);
        Expected("A.Test.expected.txt");
        string skipped = Expected("Sub", "B.Skipped.expected.txt");
        string old = Expected("Sub", "B.Old.expected.txt");

        (int exitCode, string output, _) = Run("--delete");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo($"deleted: {old}\nDeleted expected files: 1\nNot checked, the test did not run: 1\n");
        await Assert.That(File.Exists(skipped)).IsTrue();
    }

    [Test]
    public async Task AProjectWithTheRecordsOfAllItsTargetFrameworks_GivesNoWarning()
    {
        Track([CallSite("A.Test")], [Used("A.Test")], targetFrameworks: ["net10.0", "NET11.0"]);
        Track(
            [CallSite("A.Test"), CallSite("A.OnlyInNet11")],
            [Used("A.Test"), Used("A.OnlyInNet11")],
            Path.Combine(Project, "bin", "Debug", "net11.0"),
            targetFramework: "net11.0",
            targetFrameworks: ["net10.0", "net11.0"]);
        Expected("A.Test.expected.txt");
        Expected("A.OnlyInNet11.expected.txt");

        (int exitCode, string output, string error) = Run("--delete");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(error).IsEmpty();
        await Assert.That(output).IsEqualTo("No orphaned expected files.\n");
    }

    [Test]
    public async Task Delete_WithoutOrphanedFiles_DeletesNothing()
    {
        Track([CallSite("A.Test")], [Used("A.Test")]);
        string used = Expected("A.Test.expected.txt");

        (int exitCode, string output, _) = Run("--delete", Project);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No orphaned expected files.\n");
        await Assert.That(File.Exists(used)).IsTrue();
    }

    [Test]
    public async Task Delete_WithARecordOlderThanTheTestAssembly_IsAnError_AndDeletesNothing()
    {
        // The second record is fine, but one old record is enough: a test added after it looks orphaned
        string path = Track([CallSite("A.Test")], [Used("A.Test")]);
        Track([CallSite("A.Test")], [Used("A.Test")], Path.Combine(Project, "bin", "Debug", "net11.0"));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
        File.WriteAllText(Path.Combine(OutputDirectory, "Tests.dll"), "");
        string added = Expected("A.AddedAfterTheRun.expected.txt");

        (int exitCode, string output, string error) = Run("--delete");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(output).IsEmpty();
        await Assert.That(error).IsEqualTo(
            $"snapit: '{path}' is older than the test assembly next to it, so --delete deletes nothing. Run all tests with --snapit-track again.\n");
        await Assert.That(File.Exists(added)).IsTrue();
    }

    [Test]
    public async Task Delete_WithARecordOfAnotherVersion_IsAnError_AndDeletesNothing()
    {
        Track([CallSite("A.Test")], [Used("A.Test")]);
        string other = Path.Combine(Project, "bin", "Release", "net10.0", "snapit", "tracked.json");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, """{ "version": 99 }""");
        string old = Expected("A.Old.expected.txt");

        (int exitCode, string output, string error) = Run("--delete");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(output).IsEmpty();
        await Assert.That(error).StartsWith($"snapit: Cannot use '{other}': it has version 99");
        await Assert.That(File.Exists(old)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFileNewerThanEveryRecordOfItsProject_IsNotChecked_AndNeverDeleted(bool delete)
    {
        // A record of an old Release run, next to an assembly that was not built again: not too old.
        // The test A.New was added later and only ran in Debug, without tracking
        string record = Track([CallSite("A.Test")], [Used("A.Test")]);
        File.SetLastWriteTimeUtc(record, DateTime.UtcNow.AddDays(-30));
        Expected("A.Test.expected.txt");
        string added = Expected("A.New.expected.txt");
        string old = Expected("A.Old.expected.txt");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-60));

        (int exitCode, string output, _) = delete ? Run("--delete") : Run();

        await Assert.That(exitCode).IsEqualTo(delete ? 0 : 1);
        await Assert.That(output).IsEqualTo(
            $"{(delete ? "deleted" : "orphaned")}: {old}\n{(delete ? "Deleted" : "Orphaned")} expected files: 1\n" +
            "Not checked, changed after the tracked run: 1\n");
        await Assert.That(File.Exists(added)).IsTrue();
        await Assert.That(File.Exists(old)).IsEqualTo(!delete);
    }

    [Test]
    public async Task AnOldRecordOfAnotherConfiguration_DoesNotHideOrphanedFiles()
    {
        // The Debug run of today knows every test, so the old Release record changes nothing
        string old = Track([CallSite("A.Test")], [Used("A.Test")], Path.Combine(Project, "bin", "Release", "net10.0"));
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30));
        Track([CallSite("A.Test")], [Used("A.Test")]);
        Expected("A.Test.expected.txt");
        string gone = Expected("A.Gone.expected.txt");

        (int exitCode, string output, _) = Run();

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo($"orphaned: {gone}\nOrphaned expected files: 1\n");
    }

    [Test]
    public async Task Delete_WithoutATrackingFile_IsAnError_AndDeletesNothing()
    {
        string file = Expected("A.Old.expected.txt");

        (int exitCode, _, string error) = Run("--delete");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error).StartsWith("snapit: No tracking files found.");
        await Assert.That(File.Exists(file)).IsTrue();
    }

    // ----- --strict -----

    [Test]
    public async Task Strict_WithARecordOlderThanTheTestAssembly_IsAnError_AndListsNothing()
    {
        string path = Track([CallSite("A.Test")], [Used("A.Test")]);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
        File.WriteAllText(Path.Combine(OutputDirectory, "Tests.dll"), "");
        Expected("A.Old.expected.txt");

        (int exitCode, string output, string error) = Run("--strict");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(output).IsEmpty();
        await Assert.That(error).IsEqualTo(
            $"snapit: '{path}' is older than the test assembly next to it. Run all tests with --snapit-track again.\n");
    }

    [Test]
    public async Task Strict_WithoutTheRecordOfATargetFramework_IsAnError_AndListsNothing()
    {
        Track([CallSite("A.Test")], [Used("A.Test")], targetFrameworks: ["net10.0", "net11.0"]);
        Expected("A.Old.expected.txt");

        (int exitCode, string output, string error) = Run("--strict");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(output).IsEmpty();
        await Assert.That(error).IsEqualTo(
            $"snapit: '{Project}' has no tracking file for net11.0. Run the tests of every target framework with --snapit-track.\n");
    }

    [Test]
    public async Task Strict_WithCompleteRecords_ListsTheOrphanedFiles()
    {
        Track([CallSite("A.Test")], [Used("A.Test")]);
        string old = Expected("A.Old.expected.txt");

        (int exitCode, string output, string error) = Run("--strict");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(error).IsEmpty();
        await Assert.That(output).IsEqualTo($"orphaned: {old}\nOrphaned expected files: 1\n");
    }

    [Test]
    public async Task Strict_DoesNotFailForAFileThatIsNotChecked()
    {
        string record = Track([CallSite("A.Test"), CallSite("A.Skipped"), CallSite("A.PerOs")], [Used("A.Test"), Used("A.PerOs.linux", "A.PerOs", os: true)]);
        File.SetLastWriteTimeUtc(record, DateTime.UtcNow.AddDays(-30));
        foreach (string name in (string[])["A.Skipped", "A.PerOs.linux", "A.PerOs.windows"])
        {
            File.SetLastWriteTimeUtc(Expected(name + ".expected.txt"), DateTime.UtcNow.AddDays(-60));
        }

        Expected("A.New.expected.txt");

        (int exitCode, string output, string error) = Run("--strict");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(error).IsEmpty();
        await Assert.That(output).IsEqualTo(
            "No orphaned expected files.\nNot checked, for another environment: 1\n" +
            "Not checked, the test did not run: 1\nNot checked, changed after the tracked run: 1\n");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Strict_WithDelete_StopsAsDeleteDoes(bool tooOld)
    {
        string path = Track([CallSite("A.Test")], [Used("A.Test")], targetFrameworks: tooOld ? null : ["net10.0", "net11.0"]);
        if (tooOld)
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
            File.WriteAllText(Path.Combine(OutputDirectory, "Tests.dll"), "");
        }

        string old = Expected("A.Old.expected.txt");

        (int exitCode, _, string error) = Run("--strict", "--delete");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error).Contains(", so --delete deletes nothing.");
        await Assert.That(File.Exists(old)).IsTrue();
    }

    [Test]
    public async Task Strict_WithDelete_AndCompleteRecords_Deletes()
    {
        Track([CallSite("A.Test")], [Used("A.Test")]);
        Expected("A.Test.expected.txt");
        string old = Expected("A.Old.expected.txt");

        (int exitCode, string output, _) = Run("--strict", "--delete");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo($"deleted: {old}\nDeleted expected files: 1\n");
    }

    [Test]
    [Arguments("diff", "--delete")]
    [Arguments("accept", "--delete")]
    [Arguments("diff", "--strict")]
    [Arguments("accept", "--strict")]
    public async Task DeleteAndStrict_AreOnlyOptionsOfOrphans(string command, string option)
    {
        StringWriter output = new();
        StringWriter error = new() { NewLine = "\n" };

        int exitCode = App.Run([command, option], output, error, color: false, _directory);

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error.ToString()).StartsWith($"snapit: Unknown option '{option}'.\n");
    }
}
