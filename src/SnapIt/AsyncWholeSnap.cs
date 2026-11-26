using System.Runtime.CompilerServices;
using SnapIt.Internal;

namespace SnapIt;

/// <summary>
/// A snapshot of an asynchronous source (<see cref="IAsyncEnumerable{T}"/>, <see cref="Stream"/>,
/// <see cref="System.IO.Pipelines.PipeReader"/>, <see cref="TextReader"/>) in whole mode. Settings are recorded; the source is read and compared
/// when the snapshot is converted to <see cref="Task"/> (design.md §3). Each method returns a new
/// builder.
/// </summary>
/// <remarks>
/// Not a ref struct, so it can live across <c>await</c>. It only wraps the recorded settings, so
/// copying it is as cheap as copying a reference.
/// </remarks>
public readonly struct AsyncWholeSnap
{
    private readonly AsyncSnapState? _state;

    internal AsyncWholeSnap(AsyncSnapState state) => _state = state;

    /// <summary>The recorded settings; missing only for <c>default(AsyncWholeSnap)</c>.</summary>
    private AsyncSnapState State => _state ?? throw AsyncSnapState.NotCreatedBySnap();

    /// <inheritdoc cref="WholeSnap.From"/>
    public AsyncWholeSnap From(IndexSelector selector) => AddFilter(isFrom: true, selector);

    /// <inheritdoc cref="WholeSnap.To"/>
    public AsyncWholeSnap To(IndexSelector selector) => AddFilter(isFrom: false, selector);

    /// <inheritdoc cref="WholeSnap.Split()"/>
    public AsyncLineSnap Split() => new(State with { Separators = LineSplitter.DefaultSeparators });

    /// <inheritdoc cref="WholeSnap.Split(ReadOnlySpan{string})"/>
    public AsyncLineSnap Split(params ReadOnlySpan<string> separators) =>
        new(State with { Separators = LineSplitter.ValidateSeparators(separators) });

    /// <summary>
    /// Switches to chunk mode: the source is read and compared <paramref name="size"/> chars at a
    /// time, so memory use does not grow with the content. Fragment sources
    /// (<see cref="IAsyncEnumerable{T}"/>) use each fragment as one chunk.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Index-based <c>From</c>/<c>To</c> were called before: they need the whole content.
    /// </exception>
    public AsyncChunkSnap Buffer(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        if (!State.WholeFilters.IsEmpty)
        {
            throw new InvalidOperationException(
                "Buffer cannot follow index-based From/To, because they need the whole content. Use the string-marker From/To after Buffer instead.");
        }

        return new(State with { BufferSize = size });
    }

    /// <inheritdoc cref="WholeSnap.WithFileName"/>
    public AsyncWholeSnap WithFileName(string fileName) => new(State with { Target = State.Target.WithFileName(fileName) });

    /// <inheritdoc cref="WholeSnap.WithParameterName"/>
    public AsyncWholeSnap WithParameterName(string name) => new(State with { Target = State.Target.WithParameterName(name) });

    /// <summary>Cancels reading the source.</summary>
    public AsyncWholeSnap WithCancellation(CancellationToken cancellationToken) =>
        new(State with { CancellationToken = cancellationToken });

    /// <summary>Allows <c>await Snap(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => State.RunAsync().GetAwaiter();

    public static implicit operator Task(AsyncWholeSnap snap) => snap.State.RunAsync();

    private AsyncWholeSnap AddFilter(bool isFrom, IndexSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return new(State with { WholeFilters = State.WholeFilters.Add(new WholeFilter(isFrom, selector)) });
    }
}
