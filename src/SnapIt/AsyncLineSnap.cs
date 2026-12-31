using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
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

    /// <inheritdoc cref="LineSnap.Include"/>
    public AsyncLineSnap Include(LinePredicate predicate) => AddFilter(LineFilterKind.Include, predicate);

    /// <inheritdoc cref="LineSnap.From(LinePredicate)"/>
    public AsyncLineSnap From(LinePredicate predicate) => AddFilter(LineFilterKind.From, predicate);

    /// <inheritdoc cref="LineSnap.To(LinePredicate)"/>
    public AsyncLineSnap To(LinePredicate predicate) => AddFilter(LineFilterKind.To, predicate);

    /// <inheritdoc cref="LineSnap.From(string)"/>
    [Obsolete(LineSnap.FromTextMessage, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public AsyncLineSnap From(string marker) => throw new NotSupportedException(LineSnap.FromTextMessage);

    /// <inheritdoc cref="LineSnap.To(string)"/>
    [Obsolete(LineSnap.ToTextMessage, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public AsyncLineSnap To(string marker) => throw new NotSupportedException(LineSnap.ToTextMessage);

    /// <inheritdoc cref="LineSnap.Replace(Regex, string)"/>
    public AsyncLineSnap Replace(Regex regex, string replacement) => Add(LineFilter.ForReplace(regex, replacement));

    /// <inheritdoc cref="LineSnap.Replace(string, string)"/>
    public AsyncLineSnap Replace(string oldValue, string newValue) => Add(LineFilter.ForReplace(oldValue, newValue));

    /// <inheritdoc cref="LineSnap.Replace(Regex, MatchEvaluator)"/>
    public AsyncLineSnap Replace(Regex regex, MatchEvaluator evaluator) => Add(LineFilter.ForReplace(regex, evaluator));

    /// <inheritdoc cref="WholeSnap.Replace(ReadOnlySpan{Replacement})"/>
    public AsyncLineSnap Replace(params ReadOnlySpan<Replacement> replacements)
    {
        AsyncLineSnap snap = this;
        foreach (Replacement replacement in replacements)
        {
            ArgumentNullException.ThrowIfNull(replacement);
            snap = snap.Add(replacement.Line);
        }

        return snap;
    }

    /// <inheritdoc cref="LineSnap.ScrubGuids"/>
    public AsyncLineSnap ScrubGuids() => Add(LineFilter.ForNumbered(Numbering.Guid, Numbering.ForGuids));

    /// <inheritdoc cref="LineSnap.ScrubDateTimes"/>
    public AsyncLineSnap ScrubDateTimes() => Add(LineFilter.ForNumbered(Numbering.IsoDateTime, Numbering.ForDateTimes));

    /// <inheritdoc cref="WholeSnap.WithName"/>
    public AsyncLineSnap WithName(string name) => new(State with { Target = State.Target.WithName(name) });

    /// <inheritdoc cref="WholeSnap.WithCaseName"/>
    public AsyncLineSnap WithCaseName(string name) => new(State with { Target = State.Target.WithCaseName(name) });

    /// <inheritdoc cref="WholeSnap.WithExtension"/>
    public AsyncLineSnap WithExtension(string extension) => new(State with { Target = State.Target.WithExtension(extension) });

    /// <inheritdoc cref="WholeSnap.PerTargetFramework"/>
    public AsyncLineSnap PerTargetFramework(bool enabled = true) => new(State with { Target = State.Target.WithVariant(SnapshotVariants.TargetFramework, enabled) });

    /// <inheritdoc cref="WholeSnap.PerOperatingSystem"/>
    public AsyncLineSnap PerOperatingSystem(bool enabled = true) => new(State with { Target = State.Target.WithVariant(SnapshotVariants.OperatingSystem, enabled) });

    /// <inheritdoc cref="WholeSnap.PerArchitecture"/>
    public AsyncLineSnap PerArchitecture(bool enabled = true) => new(State with { Target = State.Target.WithVariant(SnapshotVariants.Architecture, enabled) });

    /// <inheritdoc cref="AsyncWholeSnap.WithCancellation"/>
    public AsyncLineSnap WithCancellation(CancellationToken cancellationToken) =>
        new(State with { CancellationToken = cancellationToken });

    /// <summary>Allows <c>await Snap(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => State.RunAsync().GetAwaiter();

    public static implicit operator Task(AsyncLineSnap snap) => snap.State.RunAsync();

    private AsyncLineSnap AddFilter(LineFilterKind kind, LinePredicate predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return Add(new LineFilter(kind, predicate));
    }

    private AsyncLineSnap Add(LineFilter filter) => new(State with { LineFilters = State.LineFilters.Add(filter) });
}
