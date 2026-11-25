using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>Index-based From/To in whole mode (design.md §6.1).</summary>
public class WholeModeFilterTests
{
    private const string Content = "head [start] body [end] tail [end]";

    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    /// <summary>Runs the snapshot (it fails because there is no expected file) and returns the received content.</summary>
    private async Task<string> Received(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllText(Target.ReceivedPath);
    }

    [Test]
    public async Task From_KeepsContentFromIndex_Inclusive()
    {
        string received = await Received(() => SnapFactory.Create(Content, Target).From(s => s.IndexOf("[start]")));

        await Assert.That(received).IsEqualTo("[start] body [end] tail [end]");
    }

    [Test]
    public async Task To_KeepsContentBeforeIndex_Exclusive()
    {
        string received = await Received(() => SnapFactory.Create(Content, Target).To(s => s.IndexOf("[end]")));

        await Assert.That(received).IsEqualTo("head [start] body ");
    }

    [Test]
    public async Task To_AfterFrom_SearchesOnlyTheRemainingContent()
    {
        // "[start]" appears only after "head", so To must not find an earlier match
        string received = await Received(() => SnapFactory.Create("[x] head [start] a [x] b", Target)
            .From(s => s.IndexOf("[start]"))
            .To(s => s.IndexOf("[x]")));

        await Assert.That(received).IsEqualTo("[start] a ");
    }

    [Test]
    public async Task From_AfterTo_SearchesOnlyTheContentBeforeTo()
    {
        string received = await Received(() => SnapFactory.Create(Content, Target)
            .To(s => s.IndexOf("[end]"))
            .From(s => s.IndexOf("body")));

        await Assert.That(received).IsEqualTo("body ");
    }

    [Test]
    public async Task IndexAtLength_IsValid()
    {
        string received = await Received(() => SnapFactory.Create("abc", Target).From(s => s.Length));

        await Assert.That(received).IsEqualTo("");
    }

    [Test]
    [Arguments(-1, "marker was not found")]
    [Arguments(-5, "outside the content")]
    [Arguments(100, "outside the content")]
    public async Task InvalidFromIndex_FailsWithFilterException(int index, string message)
    {
        SnapshotFilterException? ex = await Assert.ThrowsAsync<SnapshotFilterException>(
            () => SnapFactory.Create(Content, Target).From(_ => index));

        await Assert.That(ex!.Message).Contains("From:");
        await Assert.That(ex.Message).Contains(message);
        await Assert.That(ex.Message).Contains("MyTest.Method");
    }

    [Test]
    public async Task InvalidToIndex_FailsWithFilterException()
    {
        SnapshotFilterException? ex = await Assert.ThrowsAsync<SnapshotFilterException>(
            () => SnapFactory.Create(Content, Target).To(s => s.IndexOf("missing")));

        await Assert.That(ex!.Message).Contains("To:");
    }

    [Test]
    public async Task FilterError_WritesNoReceivedFile_AndSkipsLaterFilters()
    {
        int laterCalls = 0;

        await Assert.ThrowsAsync<SnapshotFilterException>(() => SnapFactory.Create(Content, Target)
            .From(_ => -1)
            .To(_ => { laterCalls++; return 0; })
            .WithFileName("Renamed"));

        await Assert.That(laterCalls).IsEqualTo(0);
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }
}
