using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>The directory options stack from the outside in (design.md §7.2).</summary>
public class SnapshotDirectoryTests
{
    private static readonly string Project = Path.Combine(Path.GetTempPath(), "proj");
    private static readonly string Source = Path.Combine(Project, "Features", "Orders");

    [Test]
    public async Task NoOptions_UsesSourceDirectory()
    {
        string directory = SnapshotDirectory.Resolve(Source, Project, null);

        await Assert.That(directory).IsEqualTo(Source);
    }

    [Test]
    public async Task LocalOption_IsRelativeToSourceDirectory()
    {
        string directory = SnapshotDirectory.Resolve(Source, Project, null, "Snapshots");

        await Assert.That(directory).IsEqualTo(Path.Combine(Source, "Snapshots"));
    }

    [Test]
    public async Task LocalOptions_AreAppendedInOrder()
    {
        string directory = SnapshotDirectory.Resolve(Source, Project, null, "Outer", "Inner", "Method");

        await Assert.That(directory).IsEqualTo(Path.Combine(Source, "Outer", "Inner", "Method"));
    }

    [Test]
    public async Task LocalOptions_AreAppendedToTheGlobalDirectory()
    {
        string directory = SnapshotDirectory.Resolve(Source, Project, "Snapshots", "Class", "Method");

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Snapshots", "Features", "Orders", "Class", "Method"));
    }

    [Test]
    public async Task LocalOption_CanLeaveSourceDirectory()
    {
        string directory = SnapshotDirectory.Resolve(Source, Project, null, Path.Combine("..", "Shared"), "Method");

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Features", "Shared", "Method"));
    }

    [Test]
    public async Task GlobalOption_KeepsPathRelativeToProject()
    {
        string directory = SnapshotDirectory.Resolve(Source, Project, "Snapshots");

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Snapshots", "Features", "Orders"));
    }

    [Test]
    public async Task GlobalOption_ForFileAtProjectRoot_UsesGlobalDirectory()
    {
        string directory = SnapshotDirectory.Resolve(Project, Project, "Snapshots");

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Snapshots"));
    }

    [Test]
    public async Task GlobalOption_ForFileOutsideProject_UsesGlobalDirectory()
    {
        string outside = Path.Combine(Path.GetTempPath(), "other");

        string directory = SnapshotDirectory.Resolve(outside, Project, "Snapshots");

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Snapshots"));
    }

    [Test]
    public async Task GlobalOption_ForParentOfProject_UsesGlobalDirectory()
    {
        string parent = Path.GetDirectoryName(Project)!;

        string directory = SnapshotDirectory.Resolve(parent, Project, "Snapshots");

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Snapshots"));
    }

    [Test]
    public async Task GlobalOption_FolderNameStartingWithDots_IsInsideProject()
    {
        string source = Path.Combine(Project, "..data", "Orders");

        string directory = SnapshotDirectory.Resolve(source, Project, "Snapshots");

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Snapshots", "..data", "Orders"));
    }

    [Test]
    public async Task AbsoluteLocalOption_DropsTheLevelsBeforeIt_AndKeepsTheLevelsAfterIt()
    {
        string absolute = Path.Combine(Path.GetTempPath(), "all-snapshots");

        await Assert.That(SnapshotDirectory.Resolve(Source, Project, null, absolute)).IsEqualTo(absolute);
        await Assert.That(SnapshotDirectory.Resolve(Source, Project, "Global", "Outer", absolute, "Method"))
            .IsEqualTo(Path.Combine(absolute, "Method"));
    }

    [Test]
    public async Task AbsoluteGlobalOption_ReplacesTheProjectDirectory()
    {
        string absolute = Path.Combine(Path.GetTempPath(), "all-snapshots");

        string directory = SnapshotDirectory.Resolve(Source, Project, absolute, "Class");

        await Assert.That(directory).IsEqualTo(Path.Combine(absolute, "Features", "Orders", "Class"));
    }
}
