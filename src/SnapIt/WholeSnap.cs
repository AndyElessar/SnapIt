using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using SnapIt.Internal;

namespace SnapIt;

/// <summary>
/// A snapshot in whole mode. The content is in memory, so <c>From</c>, <c>To</c> and <c>Replace</c>
/// run at the call, and an exception of a callback or a regex comes from there. The comparison runs
/// when it is implicitly converted to <see cref="Task"/> (design.md §3).
/// </summary>
public readonly ref struct WholeSnap
{
    private readonly ReadOnlySpan<char> _content;
    private readonly SnapshotTarget _target;
    private readonly string? _filterError;   // Set by From/To; reported when the snapshot runs

    internal WholeSnap(ReadOnlySpan<char> content, SnapshotTarget target, string? filterError = null)
    {
        _content = content;
        _target = target;
        _filterError = filterError;
    }

    /// <summary>
    /// Drops everything before the first occurrence of <paramref name="marker"/>. The marker is kept.
    /// Searches only the content kept by earlier filters; matching is ordinal. If the marker is not
    /// found, the snapshot fails with <see cref="SnapshotFilterException"/> (design.md §6.1).
    /// </summary>
    public WholeSnap From(string marker)
    {
        ArgumentException.ThrowIfNullOrEmpty(marker);
        if (_filterError is not null)
        {
            return this;
        }

        int index = _content.IndexOf(marker);
        return index >= 0
            ? new(_content[index..], _target)
            : new(_content, _target, MarkerFilter.NotFound(isFrom: true, marker));
    }

    /// <summary>
    /// Drops everything after the first occurrence of <paramref name="marker"/>. The marker is kept.
    /// Searches only the content kept by earlier filters; matching is ordinal. If the marker is not
    /// found, the snapshot fails with <see cref="SnapshotFilterException"/>.
    /// </summary>
    public WholeSnap To(string marker)
    {
        ArgumentException.ThrowIfNullOrEmpty(marker);
        if (_filterError is not null)
        {
            return this;
        }

        int index = _content.IndexOf(marker);
        return index >= 0
            ? new(_content[..(index + marker.Length)], _target)
            : new(_content, _target, MarkerFilter.NotFound(isFrom: false, marker));
    }

    /// <summary>
    /// Keeps the content from the returned index (inclusive). The callback receives the content as
    /// narrowed by earlier filters. Returning -1 fails the snapshot (design.md §6.1).
    /// </summary>
    public WholeSnap FromIndex(IndexSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (_filterError is not null)
        {
            return this;
        }

        int index = selector(_content);
        return IsValid(index, out string? error)
            ? new(_content[index..], _target)
            : new(_content, _target, $"FromIndex: {error}");
    }

    /// <summary>
    /// Keeps the content before the returned index (exclusive). The callback receives the content as
    /// narrowed by earlier filters, so after <c>FromIndex</c> it only sees what follows. Returning -1
    /// fails the snapshot.
    /// </summary>
    public WholeSnap ToIndex(IndexSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (_filterError is not null)
        {
            return this;
        }

        int index = selector(_content);
        return IsValid(index, out string? error)
            ? new(_content[..index], _target)
            : new(_content, _target, $"ToIndex: {error}");
    }

    /// <summary>
    /// Replaces every match of <paramref name="regex"/>, with the same semantics as
    /// <see cref="Regex.Replace(string, string)"/> (<c>$1</c>, <c>${name}</c>, <c>$$</c>). Line endings
    /// are normalized to <c>\n</c> first, so matches may span lines. No match is not an error
    /// (design.md §6.3).
    /// </summary>
    public WholeSnap Replace(Regex regex, string replacement)
    {
        ArgumentNullException.ThrowIfNull(regex);
        ArgumentNullException.ThrowIfNull(replacement);
        return _filterError is not null
            ? this
            : new(regex.Replace(InMemoryComparison.NormalizeToString(_content), replacement), _target);
    }

    /// <summary>
    /// Replaces every occurrence of <paramref name="oldValue"/> (ordinal). Line endings in both the
    /// content and <paramref name="oldValue"/> are normalized to <c>\n</c> first.
    /// </summary>
    public WholeSnap Replace(string oldValue, string newValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(oldValue);
        ArgumentNullException.ThrowIfNull(newValue);
        if (_filterError is not null)
        {
            return this;
        }

        string content = InMemoryComparison.NormalizeToString(_content);
        return new(content.Replace(InMemoryComparison.NormalizeToString(oldValue), newValue, StringComparison.Ordinal), _target);
    }

    /// <summary>
    /// Replaces every match of <paramref name="regex"/> with the text <paramref name="evaluator"/>
    /// returns for it, with the same semantics as <see cref="Regex.Replace(string, MatchEvaluator)"/>.
    /// Line endings are normalized to <c>\n</c> first. State kept by the evaluator is the caller's.
    /// </summary>
    public WholeSnap Replace(Regex regex, MatchEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(regex);
        ArgumentNullException.ThrowIfNull(evaluator);
        return _filterError is not null
            ? this
            : new(regex.Replace(InMemoryComparison.NormalizeToString(_content), evaluator), _target);
    }

    /// <summary>
    /// Applies reusable replacements in order; the same as calling <c>Replace</c> for each
    /// (design.md §6.3).
    /// </summary>
    public WholeSnap Replace(params ReadOnlySpan<Replacement> replacements)
    {
        WholeSnap snap = this;
        foreach (Replacement replacement in replacements)
        {
            ArgumentNullException.ThrowIfNull(replacement);
            snap = replacement.Whole(snap);
        }

        return snap;
    }

    /// <summary>
    /// Replaces each GUID (the hyphenated form) with <c>Guid_1</c>, <c>Guid_2</c>, ... in order of
    /// first appearance. The same GUID always gets the same number, ignoring case (design.md §6.3).
    /// </summary>
    public WholeSnap ScrubGuids() => Replace(Numbering.Guid, Numbering.ForGuids().Next);

    /// <summary>
    /// Replaces each ISO 8601 date-time (<c>2026-12-31T18:48:11</c>, with an optional fraction and an
    /// optional <c>Z</c> or offset) with <c>DateTime_1</c>, <c>DateTime_2</c>, ... in order of first
    /// appearance. The same instant always gets the same number, also when its offset or the length
    /// of its fraction is different (design.md §6.3).
    /// </summary>
    public WholeSnap ScrubDateTimes() => Replace(Numbering.IsoDateTime, Numbering.ForDateTimes().Next);

    /// <summary>
    /// Replaces the <c>{ClassName}.{MethodName}</c> part of the file name. The parameter part is kept
    /// (design.md §7.1). Characters that are not shell-safe become <c>_</c>.
    /// </summary>
    public WholeSnap WithName(string name) => new(_content, _target.WithName(name), _filterError);

    /// <summary>
    /// Replaces the parameter part of the file name with <c>@{name}</c>; an empty string removes it.
    /// In a parameterized test, build the name from the parameters so each case keeps its own file.
    /// </summary>
    public WholeSnap WithCaseName(string name) => new(_content, _target.WithCaseName(name), _filterError);

    /// <summary>
    /// Replaces the extension of the snapshot files, for example <c>WithExtension("xml")</c> for
    /// <c>*.expected.xml</c>, so editors and tools know the content (design.md §7.1). Letters and
    /// digits only; a leading dot is dropped. It does not change how the content is compared.
    /// </summary>
    public WholeSnap WithExtension(string extension) => new(_content, _target.WithExtension(extension), _filterError);

    /// <summary>
    /// Gives each target framework of the test project its own snapshot files: the target framework
    /// is added to the file name, as in <c>MyTests.Summary.net10.0.expected.txt</c> (design.md §7.4).
    /// This call replaces the <c>PerTargetFramework</c> value of the options attributes.
    /// </summary>
    /// <param name="enabled">False uses one file for all target frameworks.</param>
    public WholeSnap PerTargetFramework(bool enabled = true) => new(_content, _target.WithVariant(SnapshotVariants.TargetFramework, enabled), _filterError);

    /// <summary>
    /// Gives each operating system that runs the test its own snapshot files: <c>windows</c>,
    /// <c>linux</c> or <c>macos</c> is added to the file name (design.md §7.4). This call replaces
    /// the <c>PerOperatingSystem</c> value of the options attributes.
    /// </summary>
    /// <param name="enabled">False uses one file for all operating systems.</param>
    public WholeSnap PerOperatingSystem(bool enabled = true) => new(_content, _target.WithVariant(SnapshotVariants.OperatingSystem, enabled), _filterError);

    /// <summary>
    /// Gives each CPU architecture that runs the test its own snapshot files: the architecture of the
    /// test process, such as <c>x64</c> or <c>arm64</c>, is added to the file name (design.md §7.4).
    /// This call replaces the <c>PerArchitecture</c> value of the options attributes.
    /// </summary>
    /// <param name="enabled">False uses one file for all architectures.</param>
    public WholeSnap PerArchitecture(bool enabled = true) => new(_content, _target.WithVariant(SnapshotVariants.Architecture, enabled), _filterError);

    /// <summary>Switches to line mode, splitting on <c>\r\n</c>, <c>\n</c> and <c>\r</c> (design.md §6.2).</summary>
    public LineSnap Split() => ToLines(LineSplitter.DefaultSeparators, []);

    /// <summary>Switches to line mode, splitting on the given separators. The longest match wins.</summary>
    public LineSnap Split(params ReadOnlySpan<string> separators) =>
        ToLines(LineSplitter.ValidateSeparators(separators), []);

    /// <summary>Switches to line mode with already validated separators and recorded line filters.</summary>
    internal LineSnap ToLines(ImmutableArray<string> separators, ImmutableArray<LineFilter> filters) =>
        new(_content, _target, separators, filters, _filterError);

    /// <summary>Allows <c>await Snap(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => ((Task)this).GetAwaiter();

    public static implicit operator Task(WholeSnap snap)
    {
        try
        {
            if (snap._filterError is not null)
            {
                throw new SnapshotFilterException(snap._target, snap._filterError);
            }

            SnapshotSession.Prepare(snap._target);
            InMemoryComparison.Run(snap._target, snap._content);
            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            return Task.FromException(ex);
        }
    }

    private bool IsValid(int index, out string? error)
    {
        if (index == -1)
        {
            error = "the callback returned -1, which means that the marker was not found";
        }
        else if (index < 0 || index > _content.Length)
        {
            error = $"the callback returned {index}, which is outside the content (length {_content.Length})";
        }
        else
        {
            error = null;
        }

        return error is null;
    }
}
