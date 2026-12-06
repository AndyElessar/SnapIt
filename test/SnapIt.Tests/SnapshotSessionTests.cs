using System.Text;
using SnapIt.Internal;

namespace SnapIt.Tests;

public class SnapshotSessionTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private Task Snap(string content) => SnapFactory.Create(content, Target);

    [Test]
    public async Task FirstRun_WritesReceived_AndFails()
    {
        var ex = await Assert.ThrowsAsync<SnapshotMismatchException>(() => Snap("hello"));

        await Assert.That(File.ReadAllText(Target.ReceivedPath)).IsEqualTo("hello");
        await Assert.That(ex!.Message).Contains("expected file not found");
        await Assert.That(ex.Message).EndsWith($"Run `snapit accept \"{Target.ReceivedPath}\"` to accept it.");
    }

    [Test]
    public async Task Match_DeletesReceived_AndPasses()
    {
        File.WriteAllText(Target.ExpectedPath, "hello");
        File.WriteAllText(Target.ReceivedPath, "stale");

        await Snap("hello");

        await Assert.That(File.Exists(Target.ReceivedPath)).IsFalse();
    }

    [Test]
    public async Task ALoneSurrogate_IsTheReplacementCharacterInTheFile_AndMatchesAfterAccepting()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => Snap("a\uD83Db"));
        string received = File.ReadAllText(Target.ReceivedPath);
        File.Move(Target.ReceivedPath, Target.ExpectedPath);

        await Snap("a\uD83Db");
        await SnapFactory.Create("a\uD83Db", (w, v) => w.Write(v), Target);

        await Assert.That(received).IsEqualTo($"a{ExpectedComparer.ReplacementChar}b");
    }

    [Test]
    public async Task ALoneSurrogate_InASynchronousWriter_MatchesAfterAccepting()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            async () => await SnapFactory.Create("a\uD83Db", (w, v) => w.Write(v), Target));
        File.Move(Target.ReceivedPath, Target.ExpectedPath);

        await SnapFactory.Create("a\uD83Db", (w, v) => w.Write(v), Target);

        await Assert.That(File.ReadAllText(Target.ExpectedPath)).IsEqualTo($"a{ExpectedComparer.ReplacementChar}b");
    }

    [Test]
    public async Task Match_DeletesReceived_WrittenByThisRun()
    {
        File.WriteAllText(Target.ExpectedPath, "hello");
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => Snap("other"));

        await Snap("hello");

        await Assert.That(File.Exists(Target.ReceivedPath)).IsFalse();
    }

    [Test]
    public async Task Match_KeepsReceived_WrittenByAnotherProcessDuringTheRun()
    {
        // Received files are listed on the directory's first snapshot (design.md §8)
        File.WriteAllText(Target.ExpectedPath, "hello");
        await Snap("hello");
        File.WriteAllText(Target.ReceivedPath, "from another process");

        await Snap("hello");

        await Assert.That(File.ReadAllText(Target.ReceivedPath)).IsEqualTo("from another process");
    }

    [Test]
    public async Task Mismatch_KeepsReceived_AndReportsPosition()
    {
        File.WriteAllText(Target.ExpectedPath, "line1\nline2");

        var ex = await Assert.ThrowsAsync<SnapshotMismatchException>(() => Snap("line1\nlineX"));

        await Assert.That(File.ReadAllText(Target.ReceivedPath)).IsEqualTo("line1\nlineX");
        await Assert.That(ex!.Message).Contains("line 2, column 5");
        await Assert.That(ex.ExpectedPath).IsEqualTo(Target.ExpectedPath);
        await Assert.That(ex.ReceivedPath).IsEqualTo(Target.ReceivedPath);
    }

    [Test]
    [Arguments("a\r\nb\r\n", "a\nb")]
    [Arguments("a\rb", "a\nb")]
    [Arguments("a\nb\n", "a\r\nb")]
    [Arguments("a\nb", "a\nb\n")]
    public async Task LineEndings_AndTrailingNewline_AreIgnored(string received, string expected)
    {
        File.WriteAllText(Target.ExpectedPath, expected);

        await Snap(received);
    }

    [Test]
    [Arguments("a", "ab")]
    [Arguments("ab", "a")]
    [Arguments("a\n\n", "a\n")]
    [Arguments("a\n", "a\nb")]
    public async Task LengthDifference_IsMismatch(string received, string expected)
    {
        File.WriteAllText(Target.ExpectedPath, expected);

        await Assert.ThrowsAsync<SnapshotMismatchException>(() => Snap(received));
    }

    [Test]
    public async Task Received_IsUtf8WithoutBom_AndUsesLf()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => Snap("中文\r\nb"));

        var bytes = File.ReadAllBytes(Target.ReceivedPath);
        await Assert.That(bytes).IsEquivalentTo(Encoding.UTF8.GetBytes("中文\nb"), CollectionOrdering.Matching);
    }

    [Test]
    public async Task MissingDirectory_ThrowsConfigurationException()
    {
        var target = new SnapshotTarget(Path.Combine(_dir, "missing"), "X");

        await Assert.ThrowsAsync<SnapshotConfigurationException>(() => SnapFactory.Create("x", target));
    }

    [Test]
    public async Task MissingSnapshotDirectory_IsCreated_WhenRootExists()
    {
        string snapshots = Path.Combine(_dir, "Snapshots", "Sub");
        SnapshotTarget target = new(snapshots, "X", Root: _dir);

        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("x", target));

        await Assert.That(File.Exists(target.ReceivedPath)).IsTrue();
    }

    [Test]
    public async Task MissingSnapshotDirectory_IsCreated_ForStreamedAndBinarySnapshots()
    {
        SnapshotTarget text = new(Path.Combine(_dir, "Text"), "X", Root: _dir);
        SnapshotTarget binary = new(Path.Combine(_dir, "Binary"), "X", Root: _dir);

        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create(new StringReader("x"), text));
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.CreateBinary(new MemoryStream([1]), binary));

        await Assert.That(File.ReadAllText(text.ReceivedPath)).IsEqualTo("x");
        await Assert.That(File.ReadAllBytes(Path.Combine(_dir, "Binary", "X.received.bin"))).IsEquivalentTo(new byte[] { 1 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task MissingRoot_ThrowsConfigurationException()
    {
        string root = Path.Combine(_dir, "missing");
        SnapshotTarget target = new(Path.Combine(root, "Snapshots"), "X", Root: root);

        await Assert.ThrowsAsync<SnapshotConfigurationException>(() => SnapFactory.Create("x", target));
        await Assert.That(Directory.Exists(root)).IsFalse();
    }

    [Test]
    public async Task Snap_WithoutGenerator_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Snapshot.Snap("x"));
    }
}
