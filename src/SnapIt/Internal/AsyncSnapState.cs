using System.Collections.Immutable;

namespace SnapIt.Internal;

/// <summary>
/// Settings recorded by <see cref="AsyncWholeSnap"/> and <see cref="AsyncLineSnap"/>. The source is only
/// read when the snapshot runs.
/// </summary>
/// <param name="Read">Reads the whole source as text.</param>
/// <param name="WholeFilters">Whole-mode <c>From</c>/<c>To</c>, in call order.</param>
/// <param name="Separators">Set by <c>Split</c>; default (uninitialized) in whole mode.</param>
/// <param name="LineFilters">Line-mode filters, in call order.</param>
internal sealed record AsyncSnapState(
    Func<CancellationToken, Task<string>> Read,
    SnapshotTarget Target,
    ImmutableArray<WholeFilter> WholeFilters,
    ImmutableArray<string> Separators,
    ImmutableArray<LineFilter> LineFilters,
    CancellationToken CancellationToken)
{
    public AsyncSnapState(Func<CancellationToken, Task<string>> read, SnapshotTarget target)
        : this(read, target, [], default, [], CancellationToken.None)
    {
    }

    /// <summary>For a default-initialized builder, which has no recorded settings.</summary>
    public static InvalidOperationException NotCreatedBySnap() =>
        new("This snapshot was not created by Snap(...). Do not use default(AsyncWholeSnap) or default(AsyncLineSnap).");

    public async Task RunAsync()
    {
        string content = await Read(CancellationToken).ConfigureAwait(false);
        CancellationToken.ThrowIfCancellationRequested();
        await Compare(content).ConfigureAwait(false);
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
