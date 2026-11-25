using System.Collections.Immutable;
using System.Text;

namespace SnapIt.Internal;

/// <summary>
/// Reads an asynchronous source as chunks of text, each at most <paramref name="bufferSize"/> chars
/// when the source reads into a buffer. A chunk is only valid until the next one is requested.
/// </summary>
internal delegate IAsyncEnumerable<ReadOnlyMemory<char>> ChunkSource(int bufferSize, CancellationToken cancellationToken);

/// <summary>
/// Settings recorded by <see cref="AsyncWholeSnap"/>, <see cref="AsyncLineSnap"/> and
/// <see cref="AsyncChunkSnap"/>. The source is only read when the snapshot runs.
/// </summary>
/// <param name="WholeFilters">Whole-mode <c>From</c>/<c>To</c>, in call order.</param>
/// <param name="Separators">Set by <c>Split</c>; default (uninitialized) otherwise.</param>
/// <param name="LineFilters">Line-mode filters, in call order.</param>
/// <param name="BufferSize">Set by <c>Buffer</c>; 0 otherwise.</param>
/// <param name="Markers">Chunk-mode string markers, in call order.</param>
internal sealed record AsyncSnapState(
    ChunkSource Source,
    SnapshotTarget Target,
    ImmutableArray<WholeFilter> WholeFilters,
    ImmutableArray<string> Separators,
    ImmutableArray<LineFilter> LineFilters,
    int BufferSize,
    ImmutableArray<ChunkMarker> Markers,
    CancellationToken CancellationToken)
{
    /// <summary>Chunk size when <c>Buffer</c> is not called.</summary>
    private const int DefaultBufferSize = 4096;

    public AsyncSnapState(ChunkSource source, SnapshotTarget target)
        : this(source, target, [], default, [], 0, [], CancellationToken.None)
    {
    }

    /// <summary>For a default-initialized builder, which has no recorded settings.</summary>
    public static InvalidOperationException NotCreatedBySnap() =>
        new("This snapshot was not created by Snap(...). Do not use default(AsyncWholeSnap), default(AsyncLineSnap) or default(AsyncChunkSnap).");

    public Task RunAsync() =>
        // Index-based From/To and Split need the whole content; everything else is streamed
        WholeFilters.IsEmpty && Separators.IsDefaultOrEmpty ? StreamAsync() : ReadAllThenCompareAsync();

    /// <summary>Chunk mode, and whole mode without filters: compares chunk by chunk with bounded memory.</summary>
    private async Task StreamAsync()
    {
        using SnapshotSession session = SnapshotSession.Open(Target);
        ChunkPipeline pipeline = new(Markers, session);
        try
        {
            int bufferSize = BufferSize > 0 ? BufferSize : DefaultBufferSize;
            await foreach (ReadOnlyMemory<char> chunk in Source(bufferSize, CancellationToken).ConfigureAwait(false))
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
            throw new SnapshotFilterException($"{error} (snapshot '{Target.Name}')");
        }

        session.Complete();
    }

    private async Task ReadAllThenCompareAsync()
    {
        StringBuilder content = new();
        await foreach (ReadOnlyMemory<char> chunk in Source(DefaultBufferSize, CancellationToken).ConfigureAwait(false))
        {
            CancellationToken.ThrowIfCancellationRequested();
            content.Append(chunk.Span);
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
            whole = filter.IsFrom ? whole.From(filter.Selector) : whole.To(filter.Selector);
        }

        // Split always sets at least one separator, so default or empty means whole mode
        return Separators.IsDefaultOrEmpty ? whole : whole.ToLines(Separators, LineFilters);
    }
}

/// <summary>A recorded whole-mode <c>From</c> or <c>To</c>.</summary>
internal sealed record WholeFilter(bool IsFrom, IndexSelector Selector);
