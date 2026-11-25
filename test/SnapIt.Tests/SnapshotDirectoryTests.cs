using SnapIt.Internal;

namespace SnapIt.Tests;

public class SnapshotDirectoryTests
{
    private static readonly string Project = Path.Combine(Path.GetTempPath(), "proj");
    private static readonly string Source = Path.Combine(Project, "Features", "Orders");

    [Test]
    public async Task NoOptions_UsesSourceDirectory()
    {
        string directory = SnapshotDirectory.Resolve(Source, Project, null, null);

        await Assert.That(directory).IsEqualTo(Source);
    }

    [Test]
    public async Task ClassOption_IsRelativeToSourceDirectory()
    {
        string directory = SnapshotDirectory.Resolve(Source, Project, "ignored", "Snapshots");

        await Assert.That(directory).IsEqualTo(Path.Combine(Source, "Snapshots"));
    }

    [Test]
    public async Task ClassOption_CanLeaveSourceDirectory()
    {
        string directory = SnapshotDirectory.Resolve(Source, Project, null, Path.Combine("..", "Shared"));

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Features", "Shared"));
    }

    [Test]
    public async Task GlobalOption_KeepsPathRelativeToProject()
    {
        string directory = SnapshotDirectory.Resolve(Source, Project, "Snapshots", null);

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Snapshots", "Features", "Orders"));
    }

    [Test]
    public async Task GlobalOption_ForFileAtProjectRoot_UsesGlobalDirectory()
    {
        string directory = SnapshotDirectory.Resolve(Project, Project, "Snapshots", null);

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Snapshots"));
    }

    [Test]
    public async Task GlobalOption_ForFileOutsideProject_UsesGlobalDirectory()
    {
        string outside = Path.Combine(Path.GetTempPath(), "other");

        string directory = SnapshotDirectory.Resolve(outside, Project, "Snapshots", null);

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Snapshots"));
    }

    [Test]
    public async Task GlobalOption_ForParentOfProject_UsesGlobalDirectory()
    {
        string parent = Path.GetDirectoryName(Project)!;

        string directory = SnapshotDirectory.Resolve(parent, Project, "Snapshots", null);

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Snapshots"));
    }

    [Test]
    public async Task GlobalOption_FolderNameStartingWithDots_IsInsideProject()
    {
        string source = Path.Combine(Project, "..data", "Orders");

        string directory = SnapshotDirectory.Resolve(source, Project, "Snapshots", null);

        await Assert.That(directory).IsEqualTo(Path.Combine(Project, "Snapshots", "..data", "Orders"));
    }

    [Test]
    public async Task AbsoluteOption_IsUsedAsIs()
    {
        string absolute = Path.Combine(Path.GetTempPath(), "all-snapshots");

        await Assert.That(SnapshotDirectory.Resolve(Source, Project, null, absolute)).IsEqualTo(absolute);
    }
}
