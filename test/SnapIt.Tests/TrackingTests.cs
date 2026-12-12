using SnapIt.Internal;
using TUnit.Assertions.Enums;

namespace SnapIt.Tests;

/// <summary>A run with --snapit-track or SNAPIT_TRACK records the snapshots that it uses (design.md §8).</summary>
public class TrackingTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    /// <summary>The snapshots of this test only; other tests of the process record theirs too.</summary>
    private TrackedSnapshot[] Recorded() =>
        [.. SnapshotTracking.Manifest().Snapshots.Where(s => s.Directory == _dir)];

    [Test]
    public async Task ASnapshotThatRuns_IsRecorded_WithItsPerParts()
    {
        SnapshotTracking.Start(writeAtExit: false);
        SnapshotTarget target = new(_dir, "MyTest.Method", "@p1=a")
        {
            TargetFramework = "net10.0",
            Variants = SnapshotVariants.TargetFramework,
            Format = SnapshotFormat.Json,
        };
        File.WriteAllText(target.ExpectedPath, "1");

        await (Task)SnapFactory.Create("1", target);

        TrackedSnapshot expected = new(_dir, "MyTest.Method@p1=a.net10.0", "MyTest.Method@p1=a", ".json", PerTargetFramework: true);
        await Assert.That(Recorded()).IsEquivalentTo([expected]);
    }

    [Test]
    public async Task ASnapshotThatFails_IsRecordedToo()
    {
        SnapshotTracking.Start(writeAtExit: false);
        SnapshotTarget target = new(_dir, "MyTest.Method");

        await Assert.That(async () => await (Task)SnapFactory.Create("new", target)).Throws<SnapshotMismatchException>();

        await Assert.That(Recorded().Select(s => s.Name)).IsEquivalentTo(["MyTest.Method"]);
    }

    [Test]
    public async Task RegisteredCallSites_AreInTheManifest_WithFullPaths()
    {
        string project = Path.Combine(_dir, "project") + Path.DirectorySeparatorChar;
        SnapshotTracking.RegisterCallSites(project, "net10.0", ",net10.0, net11.0 ,", () => [(Path.Combine(_dir, "project", "a", ".."), "MyTest.Method")]);

        // This process also writes a real record with SNAPIT_TRACK. With the second build, the project
        // of this test has a record of each target framework there, and snapit orphans gives no warning.
        SnapshotTracking.RegisterCallSites(project, "net11.0", "net10.0,net11.0", () => []);

        TrackingManifest manifest = SnapshotTracking.Manifest();

        TrackedProject registered = manifest.Projects.Single(p => p.Directory == project && p.TargetFramework == "net10.0");
        await Assert.That(registered.TargetFramework).IsEqualTo("net10.0");
        await Assert.That(registered.TargetFrameworks).IsEquivalentTo(["net10.0", "net11.0"], CollectionOrdering.Matching);
        await Assert.That(manifest.CallSites).Contains(new TrackedCallSite(Path.Combine(_dir, "project"), "MyTest.Method"));
    }

    [Test]
    public async Task AProjectWithOneTargetFramework_AsksForThatOne()
    {
        string project = Path.Combine(_dir, "single") + Path.DirectorySeparatorChar;
        SnapshotTracking.RegisterCallSites(project, "net10.0", "", () => []);
        string unknown = Path.Combine(_dir, "unknown") + Path.DirectorySeparatorChar;
        SnapshotTracking.RegisterCallSites(unknown, "", "", () => []);

        TrackingManifest manifest = SnapshotTracking.Manifest();

        await Assert.That(manifest.Projects.Single(p => p.Directory == project).TargetFrameworks).IsEquivalentTo(["net10.0"]);
        await Assert.That(manifest.Projects.Single(p => p.Directory == unknown).TargetFrameworks).IsEmpty();
    }

    [Test]
    public async Task Write_ThenRead_GivesTheSameManifest()
    {
        TrackingManifest manifest = new(
            [new TrackedProject(@"C:\src\Tests\", "net10.0", ["net10.0", "net11.0"])],
            [new TrackedCallSite(@"C:\src\Tests", "OrderTests.Summary")],
            [new TrackedSnapshot(@"C:\src\Tests", "OrderTests.Summary.linux", "OrderTests.Summary", ".txt", PerOperatingSystem: true)]);
        using MemoryStream stream = new();

        manifest.Write(stream);
        TrackingManifest read = TrackingManifest.Read(stream.ToArray());

        TrackedProject project = read.Projects.Single();
        await Assert.That(project.Directory).IsEqualTo(@"C:\src\Tests\");
        await Assert.That(project.TargetFramework).IsEqualTo("net10.0");
        await Assert.That(project.TargetFrameworks).IsEquivalentTo(["net10.0", "net11.0"], CollectionOrdering.Matching);
        await Assert.That(read.CallSites).IsEquivalentTo(manifest.CallSites);
        await Assert.That(read.Snapshots).IsEquivalentTo(manifest.Snapshots);
    }

    [Test]
    public async Task Write_ReplacesTheFile_AndLeavesNoTempFile()
    {
        File.WriteAllText(Path.Combine(_dir, TrackingManifest.FileName), "old");

        SnapshotTracking.Write(_dir);

        await Assert.That(Directory.GetFiles(_dir).Select(path => Path.GetFileName(path)!)).IsEquivalentTo([TrackingManifest.FileName]);
        await Assert.That(() => TrackingManifest.Read(File.ReadAllBytes(Path.Combine(_dir, TrackingManifest.FileName)))).ThrowsNothing();
    }

    [Test]
    [Arguments("""{ "version": 2 }""", "it has version 2")]
    [Arguments("""{ "version": 1 }""", "it is not a tracking file of SnapIt.")]
    [Arguments("""{ "version": 1, "projects": [{ "directory": "C:/x" }], "callSites": [], "snapshots": [] }""", "it is not a tracking file of SnapIt.")]
    [Arguments("not json", "it is not a tracking file of SnapIt.")]
    public async Task Read_AnotherVersionOrOtherContent_Throws(string json, string message)
    {
        await Assert.That(() => TrackingManifest.Read(System.Text.Encoding.UTF8.GetBytes(json)))
            .Throws<InvalidDataException>()
            .WithMessageContaining(message);
    }
}
