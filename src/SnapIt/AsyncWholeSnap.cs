using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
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
    /// <remarks>Without <c>FromIndex</c>/<c>ToIndex</c> and <c>Split</c>, the source is streamed.</remarks>
    public AsyncWholeSnap From(string marker)
    {
        ArgumentException.ThrowIfNullOrEmpty(marker);
        return Add(WholeFilter.ForMarker(isFrom: true, marker));
    }

    /// <inheritdoc cref="WholeSnap.To"/>
    /// <remarks>When streamed, reading stops once the marker is found.</remarks>
    public AsyncWholeSnap To(string marker)
    {
        ArgumentException.ThrowIfNullOrEmpty(marker);
        return Add(WholeFilter.ForMarker(isFrom: false, marker));
    }

    /// <inheritdoc cref="WholeSnap.FromIndex"/>
    /// <remarks>The source is read whole.</remarks>
    public AsyncWholeSnap FromIndex(IndexSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return Add(WholeFilter.ForIndex(isFrom: true, selector));
    }

    /// <inheritdoc cref="WholeSnap.ToIndex"/>
    /// <remarks>The source is read whole.</remarks>
    public AsyncWholeSnap ToIndex(IndexSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return Add(WholeFilter.ForIndex(isFrom: false, selector));
    }

    /// <inheritdoc cref="WholeSnap.Split()"/>
    public AsyncLineSnap Split() => new(State with { Separators = LineSplitter.DefaultSeparators });

    /// <inheritdoc cref="WholeSnap.Split(ReadOnlySpan{string})"/>
    public AsyncLineSnap Split(params ReadOnlySpan<string> separators) =>
        new(State with { Separators = LineSplitter.ValidateSeparators(separators) });

    /// <inheritdoc cref="WholeSnap.Replace(Regex, string)"/>
    /// <remarks>The source is read whole: a match may span chunks.</remarks>
    public AsyncWholeSnap Replace(Regex regex, string replacement)
    {
        ArgumentNullException.ThrowIfNull(regex);
        ArgumentNullException.ThrowIfNull(replacement);
        return Add(WholeFilter.ForStep(s => s.Replace(regex, replacement)));
    }

    /// <inheritdoc cref="WholeSnap.Replace(string, string)"/>
    /// <remarks>The source is read whole: a match may span chunks.</remarks>
    public AsyncWholeSnap Replace(string oldValue, string newValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(oldValue);
        ArgumentNullException.ThrowIfNull(newValue);
        return Add(WholeFilter.ForStep(s => s.Replace(oldValue, newValue)));
    }

    /// <inheritdoc cref="WholeSnap.Replace(Regex, MatchEvaluator)"/>
    /// <remarks>The source is read whole: a match may span chunks.</remarks>
    public AsyncWholeSnap Replace(Regex regex, MatchEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(regex);
        ArgumentNullException.ThrowIfNull(evaluator);
        return Add(WholeFilter.ForStep(s => s.Replace(regex, evaluator)));
    }

    /// <inheritdoc cref="WholeSnap.Replace(ReadOnlySpan{Replacement})"/>
    /// <remarks>The source is read whole: a match may span chunks.</remarks>
    public AsyncWholeSnap Replace(params ReadOnlySpan<Replacement> replacements)
    {
        AsyncWholeSnap snap = this;
        foreach (Replacement replacement in replacements)
        {
            ArgumentNullException.ThrowIfNull(replacement);
            snap = snap.Add(WholeFilter.ForStep(replacement.Whole));
        }

        return snap;
    }

    /// <inheritdoc cref="WholeSnap.ScrubGuids"/>
    /// <remarks>The source is read whole: a match may span chunks.</remarks>
    public AsyncWholeSnap ScrubGuids() => Add(WholeFilter.ForStep(s => s.ScrubGuids()));

    /// <inheritdoc cref="WholeSnap.ScrubDateTimes"/>
    /// <remarks>The source is read whole: a match may span chunks.</remarks>
    public AsyncWholeSnap ScrubDateTimes() => Add(WholeFilter.ForStep(s => s.ScrubDateTimes()));

    /// <inheritdoc cref="WholeSnap.WithName"/>
    public AsyncWholeSnap WithName(string name) => new(State with { Target = State.Target.WithName(name) });

    /// <inheritdoc cref="WholeSnap.WithCaseName"/>
    public AsyncWholeSnap WithCaseName(string name) => new(State with { Target = State.Target.WithCaseName(name) });

    /// <inheritdoc cref="WholeSnap.WithExtension"/>
    public AsyncWholeSnap WithExtension(string extension) => new(State with { Target = State.Target.WithExtension(extension) });

    /// <inheritdoc cref="WholeSnap.PerTargetFramework"/>
    public AsyncWholeSnap PerTargetFramework(bool enabled = true) => new(State with { Target = State.Target.WithVariant(SnapshotVariants.TargetFramework, enabled) });

    /// <inheritdoc cref="WholeSnap.PerOperatingSystem"/>
    public AsyncWholeSnap PerOperatingSystem(bool enabled = true) => new(State with { Target = State.Target.WithVariant(SnapshotVariants.OperatingSystem, enabled) });

    /// <inheritdoc cref="WholeSnap.PerArchitecture"/>
    public AsyncWholeSnap PerArchitecture(bool enabled = true) => new(State with { Target = State.Target.WithVariant(SnapshotVariants.Architecture, enabled) });

    /// <summary>Cancels reading the source.</summary>
    public AsyncWholeSnap WithCancellation(CancellationToken cancellationToken) =>
        new(State with { CancellationToken = cancellationToken });

    /// <summary>Allows <c>await Snap(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => State.RunAsync().GetAwaiter();

    public static implicit operator Task(AsyncWholeSnap snap) => snap.State.RunAsync();

    private AsyncWholeSnap Add(WholeFilter filter) => new(State with { WholeFilters = State.WholeFilters.Add(filter) });
}
