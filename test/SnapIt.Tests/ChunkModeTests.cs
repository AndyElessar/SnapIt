using System.Runtime.CompilerServices;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>Chunk mode: Buffer(n) with string-marker From/To (design.md §6.3).</summary>
public class ChunkModeTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private async Task<string> Received(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllText(Target.ReceivedPath);
    }

    private AsyncWholeSnap FromText(string text) => SnapFactory.Create(new StringReader(text), Target);

    [Test]
    [MethodDataSource(nameof(BufferSizes))]
    public async Task MarkersAreFound_AtEveryChunkBoundary(int bufferSize)
    {
        string received = await Received(() => FromText("head [START] body [END] tail").Buffer(bufferSize).From("[START]").To("[END]"));

        await Assert.That(received).IsEqualTo("[START] body [END]");
    }

    public static IEnumerable<int> BufferSizes() => Enumerable.Range(1, 30);

    [Test]
    [MethodDataSource(nameof(BufferSizes))]
    public async Task MarkerWithRepeatedPrefix_IsFound(int bufferSize)
    {
        // The first "aa" is a false start: the tail must still find "aab" one char later
        string received = await Received(() => FromText("xaaab-y").Buffer(bufferSize).From("aab"));

        await Assert.That(received).IsEqualTo("aab-y");
    }

    [Test]
    public async Task FromOnly_TakesEverythingToTheEnd()
    {
        string received = await Received(() => FromText("a b c").Buffer(2).From("b"));

        await Assert.That(received).IsEqualTo("b c");
    }

    [Test]
    public async Task ToOnly_TakesEverythingFromTheStart()
    {
        string received = await Received(() => FromText("a b c").Buffer(2).To("b"));

        await Assert.That(received).IsEqualTo("a b");
    }

    [Test]
    public async Task MarkersRunInCallOrder_OnTheOutputOfEarlierMarkers()
    {
        // The second From only searches after the first marker
        string received = await Received(() => FromText("b1 a b2 c b3").Buffer(3).From("a").From("b").To("c"));

        await Assert.That(received).IsEqualTo("b2 c");
    }

    [Test]
    public async Task SingleCharMarkers_Work()
    {
        string received = await Received(() => FromText("x[y]z").Buffer(1).From("[").To("]"));

        await Assert.That(received).IsEqualTo("[y]");
    }

    [Test]
    public async Task FragmentsAreChunks_AndMarkersSpanFragments()
    {
        string received = await Received(() =>
            SnapFactory.Create(Produce(["he", "ad [ST", "AR", "T] bo", "dy"]), Target).Buffer(1024).From("[START]"));

        await Assert.That(received).IsEqualTo("[START] body");
    }

    [Test]
    public async Task LineEndings_AreNormalized_AcrossChunks()
    {
        string received = await Received(() => FromText("a\r\nb\r\nc").Buffer(2));

        await Assert.That(received).IsEqualTo("a\nb\nc");
    }

    [Test]
    public async Task To_StopsReading()
    {
        LimitedReader reader = new("head [END]", maxReads: 3);

        string received = await Received(() => SnapFactory.Create(reader, Target).Buffer(4).To("[END]"));

        await Assert.That(received).IsEqualTo("head [END]");
        await Assert.That(reader.IsDisposed).IsTrue();
    }

    [Test]
    public async Task MissingMarker_FailsWithFilterException_AndKeepsNoFile()
    {
        SnapshotFilterException? error = await Assert.ThrowsAsync<SnapshotFilterException>(() =>
            FromText("a b c").Buffer(2).From("a").To("missing"));

        await Assert.That(error!.Message).Contains("To: the marker \"missing\" was not found");
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task Matching_DeletesReceived()
    {
        File.WriteAllText(Target.ExpectedPath, "[A]");

        await FromText("x [A] y").Buffer(2).From("[").To("]");

        await Assert.That(File.Exists(Target.ReceivedPath)).IsFalse();
    }

    [Test]
    public async Task InvalidArguments_Throw()
    {
        await Assert.That(() => FromText("x").Buffer(0)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => FromText("x").Buffer(1).From("")).Throws<ArgumentException>();
        await Assert.That(() => FromText("x").From(s => 0).Buffer(1))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Buffer cannot follow index-based From/To");
    }

    private static async IAsyncEnumerable<string> Produce(IEnumerable<string> items, [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (string item in items)
        {
            await Task.Yield();
            yield return item;
        }
    }

    /// <summary>Returns the text, then endless 'x' chars; fails if read more than <paramref name="maxReads"/> times.</summary>
    private sealed class LimitedReader(string text, int maxReads) : TextReader
    {
        private int _position;
        private int _reads;

        public bool IsDisposed { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        {
            if (++_reads > maxReads)
            {
                throw new InvalidOperationException("Read after the To marker was found.");
            }

            Span<char> span = buffer.Span;
            for (int i = 0; i < span.Length; i++)
            {
                span[i] = _position < text.Length ? text[_position] : 'x';
                _position++;
            }

            return ValueTask.FromResult(span.Length);
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
