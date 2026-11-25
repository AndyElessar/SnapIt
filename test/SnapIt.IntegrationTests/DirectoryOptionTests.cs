namespace SnapIt.IntegrationTests;

[SnapItOptions(Directory = "Snapshots")]
public class DirectoryOptionTests
{
    [Test]
    public Task StoredInSubdirectory() => Snap("stored in Snapshots/");
}
