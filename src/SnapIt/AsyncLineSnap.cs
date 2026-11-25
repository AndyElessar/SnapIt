using System.Runtime.CompilerServices;
using SnapIt.Internal;

namespace SnapIt;

/// <summary>
/// A snapshot of an asynchronous source in line mode, created by <see cref="AsyncWholeSnap.Split()"/>.
/// Filters behave as in <see cref="LineSnap"/> (design.md §6.2). Each method returns a new builder.
/// </summary>
public readonly struct AsyncLineSnap
{
    private readonly AsyncSnapState? _state;

    internal AsyncLineSnap(AsyncSnapState state) => _state = state;

    /// <summary>The recorded settings; missing only for <c>default(AsyncLineSnap)</c>.</summary>
    private AsyncSnapState State => _state ?? throw AsyncSnapState.NotCreatedBySnap();

    /// <inheritdoc cref="LineSnap.Exclude"/>
    public AsyncLineSnap Exclude(LinePredicate predicate) => AddFilter(LineFilterKind.Exclude, predicate);

    /// <inheritdoc cref="LineSnap.From"/>
    public AsyncLineSnap From(LinePredicate predicate) => AddFilter(LineFilterKind.From, predicate);

    /// <inheritdoc cref="LineSnap.To"/>
    public AsyncLineSnap To(LinePredicate predicate) => AddFilter(LineFilterKind.To, predicate);

    /// <inheritdoc cref="WholeSnap.WithFileName"/>
    public AsyncLineSnap WithFileName(string fileName) => new(State with { Target = State.Target.WithFileName(fileName) });

    /// <inheritdoc cref="WholeSnap.WithParameterName"/>
    public AsyncLineSnap WithParameterName(string name) => new(State with { Target = State.Target.WithParameterName(name) });

    /// <inheritdoc cref="AsyncWholeSnap.WithCancellation"/>
    public AsyncLineSnap WithCancellation(CancellationToken cancellationToken) =>
        new(State with { CancellationToken = cancellationToken });

    /// <summary>Allows <c>await Snap(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => State.RunAsync().GetAwaiter();

    public static implicit operator Task(AsyncLineSnap snap) => snap.State.RunAsync();

    private AsyncLineSnap AddFilter(LineFilterKind kind, LinePredicate predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return new(State with { LineFilters = State.LineFilters.Add(new LineFilter(kind, predicate)) });
    }
}
