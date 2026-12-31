using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using SnapIt.Internal;

namespace SnapIt;

/// <summary>
/// A snapshot in line mode, created by <see cref="WholeSnap.Split()"/>. Filters are recorded in call
/// order and run line by line when the snapshot is converted to <see cref="Task"/> (design.md §6.2).
/// Every kept line ends with <c>\n</c>.
/// </summary>
public readonly ref struct LineSnap
{
    private readonly ReadOnlySpan<char> _content;
    private readonly SnapshotTarget _target;
    private readonly ImmutableArray<string> _separators;
    private readonly ImmutableArray<LineFilter> _filters;
    private readonly string? _filterError;   // From whole-mode filters before Split
    private readonly string[]? _lines;       // The elements of SnapLines, instead of content and separators

    internal LineSnap(
        ReadOnlySpan<char> content,
        SnapshotTarget target,
        ImmutableArray<string> separators,
        ImmutableArray<LineFilter> filters,
        string? filterError,
        string[]? lines = null)
    {
        _content = content;
        _target = target;
        _separators = separators;
        _filters = filters;
        _filterError = filterError;
        _lines = lines;
    }

    /// <summary>Removes every line that matches.</summary>
    public LineSnap Exclude(LinePredicate predicate) => Add(LineFilterKind.Exclude, predicate);

    /// <summary>Keeps only the lines that match. No match gives an empty snapshot, not an error.</summary>
    public LineSnap Include(LinePredicate predicate) => Add(LineFilterKind.Include, predicate);

    /// <summary>
    /// Drops lines until the first match. The matching line is kept. Fails the snapshot when no line
    /// matches.
    /// </summary>
    public LineSnap From(LinePredicate predicate) => Add(LineFilterKind.From, predicate);

    /// <summary>
    /// Keeps lines up to and including the first match, and drops the rest. Fails the snapshot when no
    /// line matches.
    /// </summary>
    public LineSnap To(LinePredicate predicate) => Add(LineFilterKind.To, predicate);

    // The marker text of whole mode does not say how a line must match it. These overloads only
    // turn "cannot convert from string to LinePredicate" into an error that names the fix.
    internal const string FromTextMessage =
        "In line mode, From takes a line predicate. Use From(Line.Contains(\"...\")), or call From(\"...\") before Split().";

    internal const string ToTextMessage =
        "In line mode, To takes a line predicate. Use To(Line.Contains(\"...\")), or call To(\"...\") before Split().";

    /// <summary>Not supported. Use <see cref="From(LinePredicate)"/> with <see cref="Line.Contains"/>.</summary>
    [Obsolete(FromTextMessage, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public LineSnap From(string marker) => throw new NotSupportedException(FromTextMessage);

    /// <summary>Not supported. Use <see cref="To(LinePredicate)"/> with <see cref="Line.Contains"/>.</summary>
    [Obsolete(ToTextMessage, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public LineSnap To(string marker) => throw new NotSupportedException(ToTextMessage);

    /// <summary>
    /// Replaces every match of <paramref name="regex"/> in each line, with the same semantics as
    /// <see cref="Regex.Replace(string, string)"/>. A match never spans lines, and a replacement that
    /// contains <c>\n</c> is not split again. Later steps see the replaced line (design.md §6.3).
    /// </summary>
    public LineSnap Replace(Regex regex, string replacement) => Add(LineFilter.ForReplace(regex, replacement));

    /// <summary>Replaces every occurrence of <paramref name="oldValue"/> (ordinal) in each line.</summary>
    public LineSnap Replace(string oldValue, string newValue) => Add(LineFilter.ForReplace(oldValue, newValue));

    /// <summary>
    /// Replaces every match of <paramref name="regex"/> in each line with the text
    /// <paramref name="evaluator"/> returns for it. The evaluator is called for the matches of every
    /// line; state it keeps is the caller's.
    /// </summary>
    public LineSnap Replace(Regex regex, MatchEvaluator evaluator) => Add(LineFilter.ForReplace(regex, evaluator));

    /// <inheritdoc cref="WholeSnap.Replace(ReadOnlySpan{Replacement})"/>
    public LineSnap Replace(params ReadOnlySpan<Replacement> replacements)
    {
        LineSnap snap = this;
        foreach (Replacement replacement in replacements)
        {
            ArgumentNullException.ThrowIfNull(replacement);
            snap = snap.Add(replacement.Line);
        }

        return snap;
    }

    /// <summary>
    /// Replaces each GUID (the hyphenated form) with <c>Guid_1</c>, <c>Guid_2</c>, ... in order of
    /// first appearance. The numbers are shared by all lines (design.md §6.3).
    /// </summary>
    public LineSnap ScrubGuids() => Add(LineFilter.ForNumbered(Numbering.Guid, Numbering.ForGuids));

    /// <summary>
    /// Replaces each ISO 8601 date-time (<c>2026-12-31T18:48:11</c>, with an optional fraction and an
    /// optional <c>Z</c> or offset) with <c>DateTime_1</c>, <c>DateTime_2</c>, ... in order of first
    /// appearance. The numbers are shared by all lines (design.md §6.3).
    /// </summary>
    public LineSnap ScrubDateTimes() => Add(LineFilter.ForNumbered(Numbering.IsoDateTime, Numbering.ForDateTimes));

    /// <inheritdoc cref="WholeSnap.WithName"/>
    public LineSnap WithName(string name) =>
        new(_content, _target.WithName(name), _separators, _filters, _filterError, _lines);

    /// <inheritdoc cref="WholeSnap.WithCaseName"/>
    public LineSnap WithCaseName(string name) =>
        new(_content, _target.WithCaseName(name), _separators, _filters, _filterError, _lines);

    /// <inheritdoc cref="WholeSnap.WithExtension"/>
    public LineSnap WithExtension(string extension) =>
        new(_content, _target.WithExtension(extension), _separators, _filters, _filterError, _lines);

    /// <inheritdoc cref="WholeSnap.PerTargetFramework"/>
    public LineSnap PerTargetFramework(bool enabled = true) =>
        new(_content, _target.WithVariant(SnapshotVariants.TargetFramework, enabled), _separators, _filters, _filterError, _lines);

    /// <inheritdoc cref="WholeSnap.PerOperatingSystem"/>
    public LineSnap PerOperatingSystem(bool enabled = true) =>
        new(_content, _target.WithVariant(SnapshotVariants.OperatingSystem, enabled), _separators, _filters, _filterError, _lines);

    /// <inheritdoc cref="WholeSnap.PerArchitecture"/>
    public LineSnap PerArchitecture(bool enabled = true) =>
        new(_content, _target.WithVariant(SnapshotVariants.Architecture, enabled), _separators, _filters, _filterError, _lines);

    /// <summary>Allows <c>await Snap(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => ((Task)this).GetAwaiter();

    public static implicit operator Task(LineSnap snap)
    {
        try
        {
            snap.Run();
            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            return Task.FromException(ex);
        }
    }

    private LineSnap Add(LineFilterKind kind, LinePredicate predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return Add(new LineFilter(kind, predicate));
    }

    // A new array per call, so a builder that is reused for two chains is not changed by either
    private LineSnap Add(LineFilter filter) => _filters.IsDefault
        ? throw SnapshotSession.NotCreatedBySnap()   // default(LineSnap)
        : new(_content, _target, _separators, _filters.Add(filter), _filterError, _lines);

    private void Run()
    {
        if (_filters.IsDefault)
        {
            throw SnapshotSession.NotCreatedBySnap();
        }

        if (_filterError is not null)
        {
            throw new SnapshotFilterException(_target, _filterError);
        }

        LinePipeline pipeline = new(_filters);
        using SnapshotSession session = SnapshotSession.Open(_target);

        // Kept lines are compared as they come: nothing is kept in memory, and a match creates no
        // file (design.md §8)
        try
        {
            if (_lines is null)
            {
                LineSplitter splitter = new(_content, _separators);
                while (!pipeline.IsFinished && splitter.TryNext(out ReadOnlySpan<char> line))
                {
                    Keep(line, pipeline, session);
                }
            }
            else
            {
                KeepElements(_lines, pipeline, session);
            }
        }
        catch
        {
            // A predicate or an evaluator of the user failed: as for a filter error below
            session.Abort();
            throw;
        }

        if (pipeline.GetError() is { } error)
        {
            // A received file from an earlier run would no longer match this run, so it is removed
            session.Abort();
            throw new SnapshotFilterException(_target, error);
        }

        session.Complete();
    }

    /// <summary>Runs the filters on one line and writes it when it is kept. Every kept line ends with \n (design.md §6.2).</summary>
    private static void Keep(ReadOnlySpan<char> line, LinePipeline pipeline, SnapshotSession session)
    {
        if (pipeline.Pass(ref line))
        {
            session.Write(line);
            session.Write("\n");
        }
    }

    /// <summary>
    /// The lines of <c>SnapLines</c> (design.md §5): each element is one line, also an empty one. An
    /// element is cut at every \n it contains, and nothing is dropped.
    /// </summary>
    private static void KeepElements(string[] elements, LinePipeline pipeline, SnapshotSession session)
    {
        foreach (string element in elements)
        {
            ReadOnlySpan<char> rest = element;   // A null element is an empty line
            while (true)
            {
                if (pipeline.IsFinished)
                {
                    return;
                }

                int newline = rest.IndexOf('\n');
                if (newline < 0)
                {
                    Keep(rest, pipeline, session);
                    break;
                }

                Keep(rest[..newline], pipeline, session);
                rest = rest[(newline + 1)..];
            }
        }
    }
}
