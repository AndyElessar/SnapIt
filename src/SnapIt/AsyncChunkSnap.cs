using System.Runtime.CompilerServices;
using SnapIt.Internal;

namespace SnapIt;

/// <summary>
/// A snapshot of an asynchronous source in chunk mode, created by <see cref="AsyncWholeSnap.Buffer"/>.
/// The source is read and compared one chunk at a time, so memory use does not grow with the
/// content (design.md §6.3). Each method returns a new builder.
/// </summary>
public readonly struct AsyncChunkSnap
{
    private readonly AsyncSnapState? _state;

    internal AsyncChunkSnap(AsyncSnapState state) => _state = state;

    /// <summary>The recorded settings; missing only for <c>default(AsyncChunkSnap)</c>.</summary>
    private AsyncSnapState State => _state ?? throw AsyncSnapState.NotCreatedBySnap();

    /// <summary>
    /// Drops everything before the first occurrence of <paramref name="marker"/>. The marker is kept.
    /// If it is never found, the snapshot fails with <see cref="SnapshotFilterException"/>.
    /// </summary>
    public AsyncChunkSnap From(string marker) => Add(isFrom: true, marker);

    /// <summary>
    /// Drops everything after the first occurrence of <paramref name="marker"/>, and stops reading
    /// there. The marker is kept. If it is never found, the snapshot fails with
    /// <see cref="SnapshotFilterException"/>.
    /// </summary>
    public AsyncChunkSnap To(string marker) => Add(isFrom: false, marker);

    /// <inheritdoc cref="WholeSnap.WithFileName"/>
    public AsyncChunkSnap WithFileName(string fileName) => new(State with { Target = State.Target.WithFileName(fileName) });

    /// <inheritdoc cref="WholeSnap.WithParameterName"/>
    public AsyncChunkSnap WithParameterName(string name) => new(State with { Target = State.Target.WithParameterName(name) });

    /// <inheritdoc cref="AsyncWholeSnap.WithCancellation"/>
    public AsyncChunkSnap WithCancellation(CancellationToken cancellationToken) =>
        new(State with { CancellationToken = cancellationToken });

    /// <summary>Allows <c>await Snap(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => State.RunAsync().GetAwaiter();

    public static implicit operator Task(AsyncChunkSnap snap) => snap.State.RunAsync();

    private AsyncChunkSnap Add(bool isFrom, string marker)
    {
        ArgumentException.ThrowIfNullOrEmpty(marker);
        return new(State with { Markers = State.Markers.Add(new ChunkMarker(isFrom, marker)) });
    }
}
