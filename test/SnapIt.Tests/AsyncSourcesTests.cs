using System.Buffers;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>Asynchronous sources (design.md §5, Step 9).</summary>
public class AsyncSourcesTests
{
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

    private static async IAsyncEnumerable<T> Produce<T>(IEnumerable<T> items, [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (T item in items)
        {
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            yield return item;
        }
    }

    [Test]
    public async Task StringFragments_AreConcatenated()
    {
        string received = await Received(() => SnapFactory.Create(Produce(["Hel", "lo"]), Target));

        await Assert.That(received).IsEqualTo("Hello");
    }

    [Test]
    public async Task CharMemoryFragments_AreConcatenated()
    {
        string received = await Received(() => SnapFactory.Create(Produce(["ab".AsMemory(), "c".AsMemory()]), Target));

        await Assert.That(received).IsEqualTo("abc");
    }

    [Test]
    public async Task Utf8Fragments_DecodeCharactersSplitAcrossFragments()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("中文");
        IAsyncEnumerable<ReadOnlyMemory<byte>> fragments = Produce<ReadOnlyMemory<byte>>([bytes.AsMemory(0, 4), bytes.AsMemory(4)]);

        string received = await Received(() => SnapFactory.Create(fragments, Target));

        await Assert.That(received).IsEqualTo("中文");
    }

    [Test]
    public async Task Stream_IsReadAsUtf8_WithoutBom_AndDisposed()
    {
        TrackingStream stream = new([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("中文 stream")]);

        string received = await Received(() => SnapFactory.Create(stream, Target));

        await Assert.That(received).IsEqualTo("中文 stream");
        await Assert.That(stream.IsDisposed).IsTrue();
    }

    [Test]
    public async Task TextReader_IsReadToTheEnd_AndDisposed()
    {
        TrackingReader reader = new("line 1\nline 2");

        string received = await Received(() => SnapFactory.Create(reader, Target));

        await Assert.That(received).IsEqualTo("line 1\nline 2");
        await Assert.That(reader.IsDisposed).IsTrue();
    }

    [Test]
    public async Task AsyncLines_AreOneElementPerLine_AndSupportLineFilters()
    {
        string received = await Received(() => SnapFactory.CreateLines(Produce(["a", "skip", "b\nc", "d"]), Target)
            .Exclude(l => l.SequenceEqual("skip"))
            .To(l => l.SequenceEqual("c")));

        // An element that contains \n becomes several lines, as in the synchronous SnapLines
        await Assert.That(received).IsEqualTo("a\nb\nc\n");
    }

    [Test]
    public async Task AsyncLines_Empty_IsEmptyContent()
    {
        string received = await Received(() => SnapFactory.CreateLines(Produce<string>([]), Target));

        await Assert.That(received).IsEqualTo("");
    }

    [Test]
    public async Task PipeReader_IsReadAsUtf8_WithoutBom_AndCompleted()
    {
        TrackingPipeReader reader = new([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("中文 pipe")]);

        string received = await Received(() => SnapFactory.Create(reader, Target));

        await Assert.That(received).IsEqualTo("中文 pipe");
        await Assert.That(reader.IsCompleted).IsTrue();
    }

    [Test]
    public async Task PipeReader_StreamedMarker_StopsAtToMarker_AndIsCompleted()
    {
        TrackingPipeReader reader = new("a b c"u8.ToArray());

        string received = await Received(() => SnapFactory.Create(reader, Target).To("b"));

        await Assert.That(received).IsEqualTo("a b");
        await Assert.That(reader.IsCompleted).IsTrue();
    }

    [Test]
    public async Task PipeReader_IsCompleted_WhenTheFilterFails()
    {
        TrackingPipeReader reader = new("a\nb"u8.ToArray());

        await Assert.ThrowsAsync<SnapshotFilterException>(() =>
            SnapFactory.Create(reader, Target).Split().From(l => l.StartsWith("missing")));

        await Assert.That(reader.IsCompleted).IsTrue();
    }

    [Test]
    public async Task PipeReader_WithCancellation_StopsWaitingForData()
    {
        File.WriteAllText(Target.ReceivedPath, "old");   // From an earlier run
        Pipe pipe = new();   // Nothing is ever written, so reading waits until it is canceled
        using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SnapFactory.Create(pipe.Reader, Target).WithCancellation(cts.Token));

        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task Source_IsNotReadUntilTheSnapshotRuns()
    {
        TrackingReader reader = new("x");

        AsyncWholeSnap snap = SnapFactory.Create(reader, Target).WithName("Lazy");

        await Assert.That(reader.WasRead).IsFalse();
        await Assert.ThrowsAsync<SnapshotMismatchException>(async () => await snap);
        await Assert.That(reader.WasRead).IsTrue();
    }

    [Test]
    public async Task WholeModeFilters_AreApplied()
    {
        string received = await Received(() => SnapFactory.Create(new StringReader("head [start] body [end] tail"), Target)
            .FromIndex(s => s.IndexOf("[start]"))
            .ToIndex(s => s.IndexOf("[end]")));

        await Assert.That(received).IsEqualTo("[start] body ");
    }

    [Test]
    public async Task LineMode_FiltersApplyInCallOrder()
    {
        string received = await Received(() => SnapFactory.Create(new StringReader("a\r\nskip\r\nb\r\nc"), Target)
            .Split()
            .Exclude(l => l.SequenceEqual("skip"))
            .To(l => l.SequenceEqual("b")));

        await Assert.That(received).IsEqualTo("a\nb\n");
    }

    [Test]
    public async Task FilterError_FailsWithFilterException()
    {
        await Assert.ThrowsAsync<SnapshotFilterException>(() =>
            SnapFactory.Create(new StringReader("a\nb"), Target).Split().From(l => l.StartsWith("missing")));
    }

    [Test]
    public async Task NamingOptions_Apply()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(() =>
            SnapFactory.Create(new StringReader("x"), Target).Split().WithCaseName("Case1").WithName("Custom"));

        await Assert.That(File.Exists(Path.Combine(_dir, "Custom@Case1.received.txt"))).IsTrue();
    }

    /// <summary>The three ways an asynchronous source is read: streamed, read whole, and as the lines of SnapLines.</summary>
    private Task Run(string path, IAsyncEnumerable<string> source, CancellationToken ct = default) => path switch
    {
        "streamed" => SnapFactory.Create(source, Target).WithCancellation(ct),
        "whole" => SnapFactory.Create(source, Target).FromIndex(_ => 0).WithCancellation(ct),
        "split" => SnapFactory.Create(source, Target).Split().WithCancellation(ct),
        _ => SnapFactory.CreateLines(source, Target).WithCancellation(ct),
    };

    [Test]
    [Arguments("streamed")]
    [Arguments("whole")]
    [Arguments("split")]
    [Arguments("lines")]
    public async Task WithCancellation_StopsReading_DisposesTheSource_AndKeepsNoFile(string path)
    {
        File.WriteAllText(Target.ReceivedPath, "old");   // From an earlier run
        using CancellationTokenSource cts = new();
        TrackingSource source = new(afterFirst: cts.Cancel);

        await Assert.ThrowsAsync<OperationCanceledException>(() => Run(path, source.Read(), cts.Token));

        await Assert.That(source.IsDisposed).IsTrue();
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    [Arguments("streamed")]
    [Arguments("whole")]
    [Arguments("split")]
    [Arguments("lines")]
    public async Task SourceException_FailsTheSnapshot_Unwrapped_DisposesTheSource_AndKeepsNoFile(string path)
    {
        File.WriteAllText(Target.ReceivedPath, "old");   // From an earlier run
        InvalidOperationException error = new("boom");
        TrackingSource source = new(afterFirst: () => throw error);

        Exception? thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(path, source.Read()));

        await Assert.That(thrown).IsSameReferenceAs(error);
        await Assert.That(source.IsDisposed).IsTrue();
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    /// <summary>Gives one element, runs <paramref name="afterFirst"/>, and then would give elements for ever.</summary>
    private sealed class TrackingSource(Action afterFirst)
    {
        public bool IsDisposed { get; private set; }

        public async IAsyncEnumerable<string> Read([EnumeratorCancellation] CancellationToken ct = default)
        {
            try
            {
                yield return "first\n";
                afterFirst();
                while (true)
                {
                    await Task.Yield();
                    ct.ThrowIfCancellationRequested();
                    yield return "more\n";
                }
            }
            finally
            {
                IsDisposed = true;
            }
        }
    }

    [Test]
    public async Task ReusedBuilder_IsNotChangedByLaterCalls()
    {
        AsyncWholeSnap snap = SnapFactory.Create(new StringReader("a [b] c"), Target);
        _ = snap.From("[");

        string received = await Received(() => snap);

        await Assert.That(received).IsEqualTo("a [b] c");
    }

    [Test]
    public async Task DefaultBuilder_ThrowsClearError()
    {
        InvalidOperationException? error = await Assert.ThrowsAsync<InvalidOperationException>(() => default(AsyncWholeSnap).Split());

        await Assert.That(error!.Message).Contains("not created by Snap");
        await Assert.ThrowsAsync<InvalidOperationException>(() => (Task)default(AsyncLineSnap));
    }

    [Test]
    public async Task DefaultSynchronousBuilder_ThrowsTheSameError()
    {
        InvalidOperationException? whole = await Assert.ThrowsAsync<InvalidOperationException>(() => default(WholeSnap));
        InvalidOperationException? named = await Assert.ThrowsAsync<InvalidOperationException>(() => default(WholeSnap).WithName("x").Split());
        InvalidOperationException? lines = await Assert.ThrowsAsync<InvalidOperationException>(() => default(LineSnap));
        InvalidOperationException? binary = await Assert.ThrowsAsync<InvalidOperationException>(() => default(BinarySnap));

        foreach (InvalidOperationException? error in new[] { whole, named, lines, binary })
        {
            await Assert.That(error!.Message).Contains("not created by Snap");
        }

        await Assert.That(() => { _ = default(LineSnap).Exclude(Line.IsBlank); }).Throws<InvalidOperationException>();
    }

    private sealed class TrackingStream(byte[] bytes) : MemoryStream(bytes)
    {
        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }

    /// <summary>A pipe reader over fixed bytes that records whether it was completed.</summary>
    private sealed class TrackingPipeReader(byte[] bytes) : PipeReader
    {
        private readonly PipeReader _inner = PipeReader.Create(new ReadOnlySequence<byte>(bytes));

        public bool IsCompleted { get; private set; }

        public override void AdvanceTo(SequencePosition consumed) => _inner.AdvanceTo(consumed);

        public override void AdvanceTo(SequencePosition consumed, SequencePosition examined) => _inner.AdvanceTo(consumed, examined);

        public override void CancelPendingRead() => _inner.CancelPendingRead();

        public override void Complete(Exception? exception = null)
        {
            IsCompleted = true;
            _inner.Complete(exception);
        }

        public override ValueTask<ReadResult> ReadAsync(CancellationToken cancellationToken = default) => _inner.ReadAsync(cancellationToken);

        public override bool TryRead(out ReadResult result) => _inner.TryRead(out result);
    }

    private sealed class TrackingReader(string text) : StringReader(text)
    {
        public bool IsDisposed { get; private set; }

        public bool WasRead { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        {
            WasRead = true;
            return base.ReadAsync(buffer, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
