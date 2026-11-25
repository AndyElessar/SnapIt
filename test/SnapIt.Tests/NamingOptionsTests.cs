using SnapIt.Internal;

namespace SnapIt.Tests;

public class NamingOptionsTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method", "@p1=a");

    /// <summary>Runs the snapshot (it fails because there is no expected file) and returns the received file name.</summary>
    private async Task<string> ReceivedFileName(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return Path.GetFileName(Directory.GetFiles(_dir, "*.received.txt").Single());
    }

    [Test]
    public async Task Default_UsesBaseNameAndSuffix()
    {
        string name = await ReceivedFileName(() => SnapFactory.Create("x", Target));

        await Assert.That(name).IsEqualTo("MyTest.Method@p1=a.received.txt");
    }

    [Test]
    public async Task WithFileName_ReplacesBaseName_AndKeepsSuffix()
    {
        string name = await ReceivedFileName(() => SnapFactory.Create("x", Target).WithFileName("Custom"));

        await Assert.That(name).IsEqualTo("Custom@p1=a.received.txt");
    }

    [Test]
    public async Task WithParameterName_ReplacesSuffix()
    {
        string name = await ReceivedFileName(() => SnapFactory.Create("x", Target).WithParameterName("Case1"));

        await Assert.That(name).IsEqualTo("MyTest.Method@Case1.received.txt");
    }

    [Test]
    public async Task WithParameterName_Empty_RemovesSuffix()
    {
        string name = await ReceivedFileName(() => SnapFactory.Create("x", Target).WithParameterName(""));

        await Assert.That(name).IsEqualTo("MyTest.Method.received.txt");
    }

    [Test]
    public async Task BothOptions_CanBeCombined()
    {
        string name = await ReceivedFileName(() =>
            SnapFactory.Create("x", Target).WithParameterName("Case1").WithFileName("Custom"));

        await Assert.That(name).IsEqualTo("Custom@Case1.received.txt");
    }

    [Test]
    public async Task Names_AreMadeShellSafe()
    {
        string name = await ReceivedFileName(() =>
            SnapFactory.Create("x", Target).WithFileName("a/b c").WithParameterName("x@y"));

        await Assert.That(name).IsEqualTo("a_b_c@x_y.received.txt");
    }

    [Test]
    [Arguments("")]
    [Arguments("  ")]
    public async Task WithFileName_Blank_Throws(string fileName)
    {
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).WithFileName(fileName); }).Throws<ArgumentException>();
    }
}
