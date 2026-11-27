using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>Whole-mode From/To (string markers) and FromIndex/ToIndex (design.md §6.1).</summary>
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
    public async Task From_KeepsContentFromTheMarker_Inclusive()
    {
        string received = await Received(() => SnapFactory.Create(Content, Target).From("[start]"));

        await Assert.That(received).IsEqualTo("[start] body [end] tail [end]");
    }

    [Test]
    public async Task To_KeepsContentUpToTheFirstMarker_Inclusive()
    {
        string received = await Received(() => SnapFactory.Create(Content, Target).To("[end]"));

        await Assert.That(received).IsEqualTo("head [start] body [end]");
    }

    [Test]
    public async Task FromAndTo_KeepBothMarkers()
    {
        string received = await Received(() => SnapFactory.Create(Content, Target).From("[start]").To("[end]"));

        await Assert.That(received).IsEqualTo("[start] body [end]");
    }

    [Test]
    public async Task To_AfterFrom_SearchesOnlyTheRemainingContent()
    {
        string received = await Received(() => SnapFactory.Create("[x] head [start] a [x] b", Target).From("[start]").To("[x]"));

        await Assert.That(received).IsEqualTo("[start] a [x]");
    }

    [Test]
    public async Task From_AfterTo_SearchesOnlyTheContentBeforeTo()
    {
        string received = await Received(() => SnapFactory.Create(Content, Target).To("[end]").From("body"));

        await Assert.That(received).IsEqualTo("body [end]");
    }

    [Test]
    public async Task Markers_AreMatchedBeforeLineEndingsAreNormalized()
    {
        string received = await Received(() => SnapFactory.Create("a\r\nb\r\nc", Target).From("\r\nb"));

        await Assert.That(received).IsEqualTo("\nb\nc");
    }

    [Test]
    [Arguments(true, "From: the marker \"missing\" was not found")]
    [Arguments(false, "To: the marker \"missing\" was not found")]
    public async Task MissingMarker_FailsWithFilterException(bool isFrom, string message)
    {
        SnapshotFilterException? ex = await Assert.ThrowsAsync<SnapshotFilterException>(() =>
            isFrom ? SnapFactory.Create(Content, Target).From("missing") : SnapFactory.Create(Content, Target).To("missing"));

        await Assert.That(ex!.Message).Contains(message);
        await Assert.That(ex.Message).Contains("MyTest.Method");
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    public async Task NullOrEmptyMarker_Throws(string? marker)
    {
        await Assert.That(() => { _ = SnapFactory.Create(Content, Target).From(marker!); }).Throws<ArgumentException>();
        await Assert.That(() => { _ = SnapFactory.Create(Content, Target).To(marker!); }).Throws<ArgumentException>();
    }

    [Test]
    public async Task FromIndex_KeepsContentFromIndex_Inclusive()
    {
        string received = await Received(() => SnapFactory.Create(Content, Target).FromIndex(s => s.IndexOf("[start]")));

        await Assert.That(received).IsEqualTo("[start] body [end] tail [end]");
    }

    [Test]
    public async Task ToIndex_KeepsContentBeforeIndex_Exclusive()
    {
        string received = await Received(() => SnapFactory.Create(Content, Target).ToIndex(s => s.LastIndexOf("[end]")));

        await Assert.That(received).IsEqualTo("head [start] body [end] tail ");
    }

    [Test]
    public async Task ToIndex_AfterFromIndex_SearchesOnlyTheRemainingContent()
    {
        // "[start]" appears only after "head", so ToIndex must not find an earlier match
        string received = await Received(() => SnapFactory.Create("[x] head [start] a [x] b", Target)
            .FromIndex(s => s.IndexOf("[start]"))
            .ToIndex(s => s.IndexOf("[x]")));

        await Assert.That(received).IsEqualTo("[start] a ");
    }

    [Test]
    public async Task MarkersAndIndexes_RunInCallOrder()
    {
        string received = await Received(() => SnapFactory.Create(Content, Target)
            .ToIndex(s => s.LastIndexOf("[end]"))
            .From("body")
            .To("[end]"));

        await Assert.That(received).IsEqualTo("body [end]");
    }

    [Test]
    public async Task IndexAtLength_IsValid()
    {
        string received = await Received(() => SnapFactory.Create("abc", Target).FromIndex(s => s.Length));

        await Assert.That(received).IsEqualTo("");
    }

    [Test]
    [Arguments(-1, "marker was not found")]
    [Arguments(-5, "outside the content")]
    [Arguments(100, "outside the content")]
    public async Task InvalidFromIndex_FailsWithFilterException(int index, string message)
    {
        SnapshotFilterException? ex = await Assert.ThrowsAsync<SnapshotFilterException>(
            () => SnapFactory.Create(Content, Target).FromIndex(_ => index));

        await Assert.That(ex!.Message).Contains("FromIndex:");
        await Assert.That(ex.Message).Contains(message);
        await Assert.That(ex.Message).Contains("MyTest.Method");
    }

    [Test]
    public async Task InvalidToIndex_FailsWithFilterException()
    {
        SnapshotFilterException? ex = await Assert.ThrowsAsync<SnapshotFilterException>(
            () => SnapFactory.Create(Content, Target).ToIndex(s => s.IndexOf("missing")));

        await Assert.That(ex!.Message).Contains("ToIndex:");
    }

    [Test]
    public async Task FilterError_WritesNoReceivedFile_AndSkipsLaterFilters()
    {
        int laterCalls = 0;

        await Assert.ThrowsAsync<SnapshotFilterException>(() => SnapFactory.Create(Content, Target)
            .From("missing")
            .ToIndex(_ => { laterCalls++; return 0; })
            .WithName("Renamed"));

        await Assert.That(laterCalls).IsEqualTo(0);
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }
}
