using System.Runtime.CompilerServices;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>
/// String-marker From/To on asynchronous sources (design.md §6.1): streamed when there is no
/// FromIndex/ToIndex and no Split, read whole otherwise. Fragments are chunks, so they set the chunk
/// boundaries in these tests.
/// </summary>
public class AsyncMarkerTests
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

    /// <summary>A fragment source that splits <paramref name="text"/> into chunks of <paramref name="size"/> chars.</summary>
    private AsyncWholeSnap Chunked(string text, int size) =>
        SnapFactory.Create(Produce(text.Chunk(size).Select(c => new string(c))), Target);

    private const string TwoMarkers = "head [START] body [END] tail";
    private const string RepeatedPrefix = "xaaab-y";

    // Up to the length of the content: a larger chunk size gives the same single chunk
    public static IEnumerable<int> TwoMarkersChunkSizes() => Enumerable.Range(1, TwoMarkers.Length);

    public static IEnumerable<int> RepeatedPrefixChunkSizes() => Enumerable.Range(1, RepeatedPrefix.Length);

    [Test]
    [MethodDataSource(nameof(TwoMarkersChunkSizes))]
    public async Task MarkersAreFound_AtEveryChunkBoundary(int size)
    {
        string received = await Received(() => Chunked(TwoMarkers, size).From("[START]").To("[END]"));

        await Assert.That(received).IsEqualTo("[START] body [END]");
    }

    [Test]
    [MethodDataSource(nameof(RepeatedPrefixChunkSizes))]
    public async Task MarkerWithRepeatedPrefix_IsFound(int size)
    {
        // The first "aa" is a false start: the tail must still find "aab" one char later
        string received = await Received(() => Chunked(RepeatedPrefix, size).From("aab"));

        await Assert.That(received).IsEqualTo("aab-y");
    }

    [Test]
    public async Task MarkersRunInCallOrder_OnTheOutputOfEarlierMarkers()
    {
        // The second From only searches after the first marker
        string received = await Received(() => Chunked("b1 a b2 c b3", 3).From("a").From("b").To("c"));

        await Assert.That(received).IsEqualTo("b2 c");
    }

    [Test]
    public async Task LineEndings_AreNormalized_AcrossChunks()
    {
        string received = await Received(() => Chunked("a\r\nb\r\nc", 2));

        await Assert.That(received).IsEqualTo("a\nb\nc");
    }

    [Test]
    public async Task To_StopsReading()
    {
        LimitedReader reader = new("head [END]", maxReads: 1);

        string received = await Received(() => SnapFactory.Create(reader, Target).To("[END]"));

        await Assert.That(received).IsEqualTo("head [END]");
        await Assert.That(reader.IsDisposed).IsTrue();
    }

    [Test]
    public async Task MissingMarker_FailsWithFilterException_AndKeepsNoFile()
    {
        File.WriteAllText(Target.ReceivedPath, "old");   // From an earlier run
        SnapshotFilterException? error = await Assert.ThrowsAsync<SnapshotFilterException>(() =>
            Chunked("a b c", 2).From("a").To("missing"));

        await Assert.That(error!.Message).Contains("To: the marker \"missing\" was not found");
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task Matching_DeletesReceived()
    {
        File.WriteAllText(Target.ExpectedPath, "[A]");
        File.WriteAllText(Target.ReceivedPath, "old");   // From an earlier run

        await Chunked("x [A] y", 2).From("[").To("]");

        await Assert.That(File.Exists(Target.ReceivedPath)).IsFalse();
    }

    [Test]
    public async Task MarkersAfterFromIndex_RunInCallOrder()
    {
        string received = await Received(() => Chunked("b1 a b2 c b3", 2).FromIndex(s => s.IndexOf('a')).From("b").To("c"));

        await Assert.That(received).IsEqualTo("b2 c");
    }

    [Test]
    public async Task FromIndexAfterMarkers_SeesTheNarrowedContent()
    {
        string received = await Received(() => Chunked("x [a] [b] y", 2).From("[").To("y").FromIndex(s => s.LastIndexOf('[')));

        await Assert.That(received).IsEqualTo("[b] y");
    }

    [Test]
    public async Task MarkersBeforeSplit_AreAppliedFirst()
    {
        string received = await Received(() => Chunked("a\nb\nc\nd", 2).From("b").To("c").Split().Exclude(l => l.SequenceEqual("c")));

        await Assert.That(received).IsEqualTo("b\n");
    }

    [Test]
    public async Task NullOrEmptyMarker_Throws()
    {
        await Assert.That(() => Chunked("x", 1).From("")).Throws<ArgumentException>();
        await Assert.That(() => Chunked("x", 1).To(null!)).Throws<ArgumentException>();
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
