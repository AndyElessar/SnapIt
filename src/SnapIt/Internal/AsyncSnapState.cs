using System.Collections.Immutable;
using System.Text;

namespace SnapIt.Internal;

/// <summary>
/// Reads an asynchronous source as chunks of text, each at most <paramref name="bufferSize"/> chars
/// when the source reads into a buffer. A chunk is only valid until the next one is requested.
/// </summary>
internal delegate IAsyncEnumerable<ReadOnlyMemory<char>> ChunkSource(int bufferSize, CancellationToken cancellationToken);

/// <summary>
/// Settings recorded by <see cref="AsyncWholeSnap"/> and <see cref="AsyncLineSnap"/>. The source is
/// only read when the snapshot runs.
/// </summary>
/// <param name="WholeFilters">Whole-mode <c>From</c>/<c>To</c>/<c>FromIndex</c>/<c>ToIndex</c>/<c>Replace</c>, in call order.</param>
/// <param name="Separators">Set by <c>Split</c>; default (uninitialized) otherwise.</param>
/// <param name="LineFilters">Line-mode filters, in call order.</param>
internal sealed record AsyncSnapState(
    ChunkSource Source,
    SnapshotTarget Target,
    ImmutableArray<WholeFilter> WholeFilters,
    ImmutableArray<string> Separators,
    ImmutableArray<LineFilter> LineFilters,
    CancellationToken CancellationToken)
{
    /// <summary>Chunk size of buffered sources (design.md §6.1). Not public.</summary>
    private const int BufferSize = 4096;

    public AsyncSnapState(ChunkSource source, SnapshotTarget target)
        : this(source, target, [], default, [], CancellationToken.None)
    {
    }

    /// <inheritdoc cref="SnapshotSession.NotCreatedBySnap"/>
    public static InvalidOperationException NotCreatedBySnap() => SnapshotSession.NotCreatedBySnap();

    /// <summary>
    /// The elements of <c>SnapLines(IAsyncEnumerable&lt;string&gt;)</c>, which replace
    /// <see cref="Source"/>: each element is one line (design.md §5).
    /// </summary>
    public IAsyncEnumerable<string>? Lines { get; init; }

    public Task RunAsync() => Lines is not null
        ? ReadLinesThenCompareAsync(Lines)
        // FromIndex/ToIndex, Replace and Split need the whole content; string markers alone are streamed
        : WholeFilters.All(f => f.Marker is not null) && Separators.IsDefaultOrEmpty ? StreamAsync() : ReadAllThenCompareAsync();

    /// <summary>Reads all elements, then compares them as the synchronous <c>SnapLines</c> does.</summary>
    private async Task ReadLinesThenCompareAsync(IAsyncEnumerable<string> lines)
    {
        List<string> elements = [];
        try
        {
            await foreach (string element in lines.WithCancellation(CancellationToken).ConfigureAwait(false))
            {
                CancellationToken.ThrowIfCancellationRequested();
                elements.Add(element);
            }
        }
        catch
        {
            // Reading failed or was cancelled: a received file from an earlier run is no result of this run
            ReceivedFiles.Delete(Target);
            throw;
        }

        await CompareLines([.. elements]).ConfigureAwait(false);
    }

    /// <summary>A separate method, because the line mode builder is a ref struct (see <see cref="Compare"/>).</summary>
    private Task CompareLines(string[] elements) => new LineSnap(default, Target, Separators, LineFilters, null, elements);

    /// <summary>Compares chunk by chunk with bounded memory, running string markers on the way.</summary>
    private async Task StreamAsync()
    {
        using SnapshotSession session = SnapshotSession.Open(Target);
        ChunkPipeline pipeline = new(WholeFilters.Select(f => f.Marker!), session);
        try
        {
            await foreach (ReadOnlyMemory<char> chunk in Source(BufferSize, CancellationToken).ConfigureAwait(false))
            {
                CancellationToken.ThrowIfCancellationRequested();
                pipeline.Write(chunk.Span);
                if (pipeline.IsFinished)
                {
                    break;
                }
            }
        }
        catch
        {
            // Reading failed or was cancelled: the received file would be incomplete
            session.Abort();
            throw;
        }

        if (pipeline.GetError() is { } error)
        {
            session.Abort();
            throw new SnapshotFilterException(Target, error);
        }

        session.Complete();
    }

    private async Task ReadAllThenCompareAsync()
    {
        StringBuilder content = new();
        try
        {
            await foreach (ReadOnlyMemory<char> chunk in Source(BufferSize, CancellationToken).ConfigureAwait(false))
            {
                CancellationToken.ThrowIfCancellationRequested();
                content.Append(chunk.Span);
            }
        }
        catch
        {
            // As in ReadLinesThenCompareAsync
            ReceivedFiles.Delete(Target);
            throw;
        }

        await Compare(content.ToString()).ConfigureAwait(false);
    }

    /// <summary>
    /// The rest is synchronous and reuses the whole/line mode builders. It is a separate method
    /// because those builders are ref structs, which cannot live across an <c>await</c>.
    /// </summary>
    private Task Compare(string content)
    {
        WholeSnap whole = SnapFactory.Create(content, Target);
        foreach (WholeFilter filter in WholeFilters)
        {
            whole = filter.ApplyTo(whole);
        }

        // Split always sets at least one separator, so default or empty means whole mode
        return Separators.IsDefaultOrEmpty ? whole : whole.ToLines(Separators, LineFilters);
    }
}

/// <summary>
/// A recorded whole-mode step. <see cref="Marker"/> is set for string markers, which can be streamed;
/// every other step (FromIndex/ToIndex, Replace) needs the whole content.
/// </summary>
internal sealed record WholeFilter(MarkerFilter? Marker, Func<WholeSnap, WholeSnap> ApplyTo)
{
    public static WholeFilter ForMarker(bool isFrom, string marker) =>
        new(new MarkerFilter(isFrom, marker), s => isFrom ? s.From(marker) : s.To(marker));

    public static WholeFilter ForIndex(bool isFrom, IndexSelector selector) =>
        new(null, s => isFrom ? s.FromIndex(selector) : s.ToIndex(selector));

    public static WholeFilter ForStep(Func<WholeSnap, WholeSnap> step) => new(null, step);
}
