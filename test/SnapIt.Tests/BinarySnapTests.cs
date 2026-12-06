using System.Buffers;
using System.Text;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>Binary mode (design.md §6.4): bytes are written and compared as they are.</summary>
public class BinarySnapTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private string ExpectedPath => Path.Combine(_dir, "MyTest.Method.expected.bin");

    private string ReceivedPath => Path.Combine(_dir, "MyTest.Method.received.bin");

    /// <summary>Runs the snapshot (it fails because there is no expected file) and returns the received bytes.</summary>
    private async Task<byte[]> Received(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllBytes(ReceivedPath);
    }

    /// <summary>Returns one byte per read, so chunks never line up with the expected file's buffer.</summary>
    private sealed class TrickleStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }

    // Results

    [Test]
    public async Task FirstRun_WritesTheReceivedFile_AndFails()
    {
        SnapshotMismatchException? error = await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.CreateBinary([1, 2, 3], Target));

        await Assert.That(File.ReadAllBytes(ReceivedPath)).IsEquivalentTo(new byte[] { 1, 2, 3 }, CollectionOrdering.Matching);
        await Assert.That(error!.ExpectedPath).IsEqualTo(ExpectedPath);
        await Assert.That(error.ReceivedPath).IsEqualTo(ReceivedPath);
        await Assert.That(error.Message.ReplaceLineEndings("\n")).IsEqualTo($"""
            Snapshot expected file not found: MyTest.Method
              expected: {ExpectedPath}
              received: {ReceivedPath} (3 bytes)
            Run `snapit diff "{ReceivedPath}"` to see the content, and `snapit accept "{ReceivedPath}"` to accept it.
            """.ReplaceLineEndings("\n"));
    }

    [Test]
    public async Task Match_Passes_AndDeletesAnOlderReceivedFile()
    {
        File.WriteAllBytes(ExpectedPath, [1, 2, 3]);
        File.WriteAllBytes(ReceivedPath, [9]);

        await SnapFactory.CreateBinary([1, 2, 3], Target);

        await Assert.That(File.Exists(ReceivedPath)).IsFalse();
    }

    [Test]
    public async Task Mismatch_ReportsTheLengthsAndTheFirstDifferentOffset()
    {
        byte[] expected = new byte[300];
        byte[] content = new byte[301];
        content[0x12A] = 7;
        File.WriteAllBytes(ExpectedPath, expected);

        SnapshotMismatchException? error = await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.CreateBinary(content, Target));

        await Assert.That(File.ReadAllBytes(ReceivedPath)).IsEquivalentTo(content, CollectionOrdering.Matching);
        await Assert.That(error!.Message.ReplaceLineEndings("\n")).IsEqualTo($"""
            Snapshot mismatch: MyTest.Method
              expected: {ExpectedPath} (300 bytes)
              received: {ReceivedPath} (301 bytes)
              first difference at offset 0x12A
            Run `snapit diff "{ReceivedPath}"` to see the full diff.
            """.ReplaceLineEndings("\n"));
    }

    [Test]
    public async Task LineEndingsAndFinalNewline_AreNotNormalized()
    {
        File.WriteAllBytes(ExpectedPath, "a\nb"u8.ToArray());

        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.CreateBinary("a\r\nb"u8, Target));
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.CreateBinary("a\nb\n"u8, Target));

        await Assert.That(File.ReadAllBytes(ReceivedPath)).IsEquivalentTo("a\nb\n"u8.ToArray(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task EmptyContent_MatchesAnEmptyExpectedFile()
    {
        File.WriteAllBytes(ExpectedPath, []);

        await SnapFactory.CreateBinary(ReadOnlySpan<byte>.Empty, Target);
    }

    // Inputs

    [Test]
    public async Task Sequence_WithSeveralSegments()
    {
        byte[] received = await Received(() => SnapFactory.CreateBinary(Segments.Split([1, 2, 3, 4, 5], 2, 4), Target));

        await Assert.That(received).IsEquivalentTo(new byte[] { 1, 2, 3, 4, 5 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Memory_Array_AndArraySegment()
    {
        byte[] bytes = [1, 2, 3];

        byte[] memory = await Received(() => SnapFactory.CreateBinary(bytes.AsMemory(), Target));
        byte[] readOnly = await Received(() => SnapFactory.CreateBinary((ReadOnlyMemory<byte>)bytes, Target));
        byte[] array = await Received(() => SnapFactory.CreateBinary(bytes, Target));
        byte[] segment = await Received(() => SnapFactory.CreateBinary(new ArraySegment<byte>(bytes, 1, 2), Target));

        await Assert.That(memory).IsEquivalentTo(bytes, CollectionOrdering.Matching);
        await Assert.That(readOnly).IsEquivalentTo(bytes, CollectionOrdering.Matching);
        await Assert.That(array).IsEquivalentTo(bytes, CollectionOrdering.Matching);
        await Assert.That(segment).IsEquivalentTo(new byte[] { 2, 3 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Fragments_AreConcatenated_AndEnumeratedAtTheCall()
    {
        int enumerated = 0;
        IEnumerable<ReadOnlyMemory<byte>> Fragments()
        {
            enumerated++;
            yield return new byte[] { 1, 2 };
            yield return ReadOnlyMemory<byte>.Empty;
            yield return new byte[] { 3 };
        }

        _ = SnapFactory.CreateBinary(Fragments(), Target);   // Never runs
        int enumeratedAtTheCall = enumerated;
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.CreateBinary(Fragments(), Target));

        await Assert.That(enumeratedAtTheCall).IsEqualTo(1);
        await Assert.That(File.ReadAllBytes(ReceivedPath)).IsEquivalentTo(new byte[] { 1, 2, 3 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task AsyncFragments_AreConcatenated_ReadWhenTheSnapshotRuns_AndDisposed()
    {
        bool started = false;
        bool disposed = false;
        async IAsyncEnumerable<ReadOnlyMemory<byte>> Fragments()
        {
            started = true;
            try
            {
                yield return new byte[] { 1, 2 };
                await Task.Yield();
                yield return ReadOnlyMemory<byte>.Empty;
                yield return new byte[] { 3 };
            }
            finally
            {
                disposed = true;
            }
        }

        AsyncBinarySnap snap = SnapFactory.CreateBinary(Fragments(), Target);
        bool startedAtTheCall = started;
        byte[] received = await Received(() => snap);

        await Assert.That(startedAtTheCall).IsFalse();
        await Assert.That(received).IsEquivalentTo(new byte[] { 1, 2, 3 }, CollectionOrdering.Matching);
        await Assert.That(disposed).IsTrue();
    }

    [Test]
    public async Task AsyncFragments_Cancelled_PassTheTokenToTheSource()
    {
        static async IAsyncEnumerable<ReadOnlyMemory<byte>> Fragments(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Delay(Timeout.Infinite, ct);
            yield return new byte[] { 1 };
        }

        using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SnapFactory.CreateBinary(Fragments(), Target).WithCancellation(cts.Token));

        await Assert.That(File.Exists(ReceivedPath)).IsFalse();
    }

    [Test]
    public async Task PipeReader_IsReadAndCompleted()
    {
        MemoryStream stream = new([1, 2, 3]);
        System.IO.Pipelines.PipeReader reader = System.IO.Pipelines.PipeReader.Create(stream);   // Completing it disposes the stream

        byte[] received = await Received(() => SnapFactory.CreateBinary(reader, Target));

        await Assert.That(received).IsEquivalentTo(new byte[] { 1, 2, 3 }, CollectionOrdering.Matching);
        await Assert.That(stream.CanRead).IsFalse();
    }

    [Test]
    public async Task NullSources_ThrowAtOnce()
    {
        await Assert.That(() => { _ = SnapFactory.CreateBinary((IEnumerable<ReadOnlyMemory<byte>>)null!, Target); }).Throws<ArgumentNullException>();
        await Assert.That(() => { _ = SnapFactory.CreateBinary((IAsyncEnumerable<ReadOnlyMemory<byte>>)null!, Target); }).Throws<ArgumentNullException>();
        await Assert.That(() => { _ = SnapFactory.CreateBinary((System.IO.Pipelines.PipeReader)null!, Target); }).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task Writer_WritesTheValue()
    {
        byte[] received = await Received(() =>
            SnapFactory.CreateBinary("héllo", (w, v) => w.Write(Encoding.UTF8.GetBytes(v)), Target));

        await Assert.That(received).IsEquivalentTo(Encoding.UTF8.GetBytes("héllo"), CollectionOrdering.Matching);
    }

    [Test]
    public async Task Writer_Null_ThrowsAtOnce()
    {
        await Assert.That(() => { _ = SnapFactory.CreateBinary(1, (SnapBinaryWriter<int>)null!, Target); }).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task Writer_Exception_IsThrownBySnapBinary_Unwrapped()
    {
        InvalidOperationException error = new("boom");
        Exception? thrown = null;

        try
        {
            _ = SnapFactory.CreateBinary(1, (_, _) => throw error, Target);
        }
        catch (Exception ex)
        {
            thrown = ex;
        }

        await Assert.That(thrown).IsSameReferenceAs(error);
    }

    [Test]
    public async Task Writer_GetsANullValueAsIs()
    {
        byte[] received = await Received(() =>
            SnapFactory.CreateBinary((string?)null, (w, v) => w.Write([(byte)(v is null ? 0 : 1)]), Target));

        await Assert.That(received).IsEquivalentTo(new byte[] { 0 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Writer_ThatWritesNothing_IsAnEmptySnapshot()
    {
        byte[] received = await Received(() => SnapFactory.CreateBinary(1, (_, _) => { }, Target));

        await Assert.That(received).IsEmpty();
    }

    // Stream

    [Test]
    public async Task Stream_IsReadAndDisposed()
    {
        MemoryStream stream = new([1, 2, 3]);

        byte[] received = await Received(() => SnapFactory.CreateBinary(stream, Target));

        await Assert.That(received).IsEquivalentTo(new byte[] { 1, 2, 3 }, CollectionOrdering.Matching);
        await Assert.That(stream.CanRead).IsFalse();
    }

    [Test]
    public async Task Stream_Match_Passes_AndDeletesAnOlderReceivedFile()
    {
        File.WriteAllBytes(ExpectedPath, [1, 2, 3]);
        File.WriteAllBytes(ReceivedPath, [9]);

        await SnapFactory.CreateBinary(new MemoryStream([1, 2, 3]), Target);

        await Assert.That(File.Exists(ReceivedPath)).IsFalse();
    }

    [Test]
    public async Task Stream_Cancelled_LeavesNoReceivedFile_AndDisposesTheStream()
    {
        File.WriteAllBytes(ReceivedPath, [9]);
        MemoryStream stream = new([1, 2, 3]);
        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SnapFactory.CreateBinary(stream, Target).WithCancellation(cts.Token));

        await Assert.That(File.Exists(ReceivedPath)).IsFalse();
        await Assert.That(stream.CanRead).IsFalse();
    }

    [Test]
    public async Task DefaultAsyncBinarySnap_Throws()
    {
        await Assert.That(() => (Task)default(AsyncBinarySnap)).Throws<InvalidOperationException>();
    }

    // Names

    [Test]
    public async Task WithNameAndCaseName_NameTheBinFiles()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.CreateBinary([1], Target).WithName("Shared").WithCaseName("a"));
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.CreateBinary(new MemoryStream([1]), Target).WithName("Shared").WithCaseName("b"));

        await Assert.That(File.Exists(Path.Combine(_dir, "Shared@a.received.bin"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(_dir, "Shared@b.received.bin"))).IsTrue();
    }

    [Test]
    public async Task TextAndBinarySnapshots_WithTheSameName_Fail()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("text", Target));

        SnapshotConfigurationException? error = await Assert.ThrowsAsync<SnapshotConfigurationException>(
            () => SnapFactory.CreateBinary([1], Target));

        await Assert.That(error!.Message).Contains("both a text snapshot and a binary snapshot");
    }

    // Both comparison paths (design.md §8): in memory for synchronous inputs, streamed for a Stream

    private record Outcome(string? Error, string? Received);

    /// <summary>Runs one path in its own directory; the directory is replaced with &lt;dir&gt; in the message.</summary>
    private async Task<Outcome> Run(string path, byte[]? expected, Func<SnapshotTarget, Task> snap)
    {
        string dir = Path.Combine(_dir, path);
        Directory.CreateDirectory(dir);
        if (expected is not null)
        {
            File.WriteAllBytes(Path.Combine(dir, "MyTest.Method.expected.bin"), expected);
        }

        string? error = null;
        try
        {
            await snap(new SnapshotTarget(dir, "MyTest.Method"));
        }
        catch (SnapshotMismatchException ex)
        {
            error = ex.Message.Replace(dir, "<dir>");
        }

        string received = Path.Combine(dir, "MyTest.Method.received.bin");
        return new(error, File.Exists(received) ? Convert.ToHexString(File.ReadAllBytes(received)) : null);
    }

    private async Task AssertSameOutcome(byte[] content, byte[]? expected)
    {
        Outcome inMemory = await Run("sync", expected, t => SnapFactory.CreateBinary(content, t));
        Outcome streamed = await Run("stream", expected, t => SnapFactory.CreateBinary(new MemoryStream(content), t));
        Outcome trickled = await Run("trickle", expected, t => SnapFactory.CreateBinary(new TrickleStream(content), t));

        Outcome fragments = await Run("fragments", expected, t => SnapFactory.CreateBinary(Split(content), t));
        Outcome asyncFragments = await Run("async-fragments", expected, t => SnapFactory.CreateBinary(Split(content).ToAsyncEnumerable(), t));

        await Assert.That(streamed).IsEqualTo(inMemory);
        await Assert.That(trickled).IsEqualTo(inMemory);
        await Assert.That(fragments).IsEqualTo(inMemory);
        await Assert.That(asyncFragments).IsEqualTo(inMemory);
    }

    /// <summary>Fragments of 1, 2, 3, ... up to 100,000 bytes, so they never line up with a buffer.</summary>
    private static IEnumerable<ReadOnlyMemory<byte>> Split(byte[] content)
    {
        int size = 1;
        for (int start = 0; start < content.Length; start += size, size = Math.Min(size * 7, 100_000))
        {
            yield return content.AsMemory(start, Math.Min(size, content.Length - start));
        }
    }

    [Test]
    [Arguments("abc", "abc")]      // Match
    [Arguments("", "")]
    [Arguments("abc", "abx")]      // Different content
    [Arguments("xbc", "abc")]
    [Arguments("ab", "abc")]       // Content shorter
    [Arguments("abc", "ab")]       // Content longer
    [Arguments("", "a")]
    [Arguments("a", "")]
    [Arguments("a\r\n", "a\n")]    // No normalization
    public async Task BothPaths_GiveTheSameResult(string content, string expected) =>
        await AssertSameOutcome(Encoding.Latin1.GetBytes(content), Encoding.Latin1.GetBytes(expected));

    [Test]
    [Arguments("abc")]
    [Arguments("")]
    public async Task BothPaths_WithoutExpectedFile_WriteTheSameReceivedFile(string content) =>
        await AssertSameOutcome(Encoding.Latin1.GetBytes(content), expected: null);

    [Test]
    [Arguments(-1, 0)]        // Match
    [Arguments(0, 0)]
    [Arguments(4095, 0)]      // Around the block read from a stream
    [Arguments(4096, 0)]
    [Arguments(65_535, 0)]    // Around the block read from the expected file
    [Arguments(65_536, 0)]
    [Arguments(199_999, 0)]
    [Arguments(-1, 1)]        // Expected is one byte longer
    [Arguments(-1, -1)]       // Expected is one byte shorter
    [Arguments(-1, -70_000)]  // Expected ends in an earlier block
    public async Task BothPaths_GiveTheSameResult_ForContentLargerThanTheBuffer(int differentAt, int expectedLengthChange)
    {
        byte[] content = new byte[200_000];
        Random.Shared.NextBytes(content);
        byte[] expected = new byte[content.Length + expectedLengthChange];
        content.AsSpan(0, Math.Min(content.Length, expected.Length)).CopyTo(expected);
        if (differentAt >= 0)
        {
            expected[differentAt] ^= 0xFF;
        }

        await AssertSameOutcome(content, expected);
    }
}
