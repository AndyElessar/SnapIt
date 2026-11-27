namespace SnapIt.TUnit.IntegrationTests;

public class NamingOptionTests
{
    [Test]
    public Task CustomName() => Snap("custom file name").WithName("NamingOptionTests.Renamed");

    [Test]
    [Arguments("a very long argument value that we do not want in the file name", "Long")]
    [Arguments("short", "Short")]
    public Task CustomCaseName(string value, string name) => Snap(value).WithCaseName(name);

    [Test]
    public async Task TwoSnapshotsInOneTest()
    {
        await Snap("first");
        await Snap("second").WithCaseName("second");
    }

    [Test]
    public Task FromHelper() => SnapshotHelper.Check("from helper");
}

public static class SnapshotHelper
{
    // Not a test method: allowed because the call chain names the file (otherwise SNAP001)
    public static Task Check(string value) => Snap(value).WithName("SnapshotHelper.Shared");
}
