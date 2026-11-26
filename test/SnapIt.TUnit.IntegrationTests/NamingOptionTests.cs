namespace SnapIt.TUnit.IntegrationTests;

public class NamingOptionTests
{
    [Test]
    public Task CustomFileName() => Snap("custom file name").WithFileName("NamingOptionTests.Renamed");

    [Test]
    [Arguments("a very long argument value that we do not want in the file name", "Long")]
    [Arguments("short", "Short")]
    public Task CustomParameterName(string value, string name) => Snap(value).WithParameterName(name);

    [Test]
    public async Task TwoSnapshotsInOneTest()
    {
        await Snap("first");
        await Snap("second").WithFileName("NamingOptionTests.TwoSnapshotsInOneTest.Second");
    }

    [Test]
    public Task FromHelper() => SnapshotHelper.Check("from helper");
}

public static class SnapshotHelper
{
    // Not a test method: allowed because the call chain names the file (otherwise SNAP001)
    public static Task Check(string value) => Snap(value).WithFileName("SnapshotHelper.Shared");
}
