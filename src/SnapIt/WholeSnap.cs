using System.Runtime.CompilerServices;
using SnapIt.Internal;

namespace SnapIt;

/// <summary>
/// A snapshot in whole mode. It only records settings; the comparison runs when it is implicitly
/// converted to <see cref="Task"/> (design.md §3).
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
    /// Keeps the content from the returned index (inclusive). The callback receives the content as
    /// narrowed by earlier <c>From</c>/<c>To</c> calls (design.md §6.1).
    /// </summary>
    public WholeSnap From(IndexSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (_filterError is not null)
        {
            return this;
        }

        int index = selector(_content);
        return IsValid(index, out string? error)
            ? new(_content[index..], _target)
            : new(_content, _target, $"From: {error}");
    }

    /// <summary>
    /// Keeps the content before the returned index (exclusive). The callback receives the content as
    /// narrowed by earlier <c>From</c>/<c>To</c> calls, so after <c>From</c> it only sees what follows.
    /// </summary>
    public WholeSnap To(IndexSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (_filterError is not null)
        {
            return this;
        }

        int index = selector(_content);
        return IsValid(index, out string? error)
            ? new(_content[..index], _target)
            : new(_content, _target, $"To: {error}");
    }

    /// <summary>
    /// Replaces the <c>{ClassName}.{MethodName}</c> part of the file name. The parameter part is kept
    /// (design.md §7.1). Characters that are not shell-safe become <c>_</c>.
    /// </summary>
    public WholeSnap WithFileName(string fileName) => new(_content, _target.WithFileName(fileName), _filterError);

    /// <summary>
    /// Replaces the parameter part of the file name with <c>@{name}</c>. An empty string removes the
    /// parameter part.
    /// </summary>
    public WholeSnap WithParameterName(string name) => new(_content, _target.WithParameterName(name), _filterError);

    /// <summary>Switches to line mode, splitting on <c>\r\n</c>, <c>\n</c> and <c>\r</c> (design.md §6.2).</summary>
    public LineSnap Split() => new(_content, _target, LineSplitter.DefaultSeparators, [], _filterError);

    /// <summary>Switches to line mode, splitting on the given separators. The longest match wins.</summary>
    public LineSnap Split(params ReadOnlySpan<string> separators)
    {
        if (separators.IsEmpty)
        {
            throw new ArgumentException("At least one separator is required.", nameof(separators));
        }

        foreach (string separator in separators)
        {
            ArgumentException.ThrowIfNullOrEmpty(separator, nameof(separators));
        }

        return new(_content, _target, [.. separators], [], _filterError);
    }

    /// <summary>Allows <c>await Snap(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => ((Task)this).GetAwaiter();

    public static implicit operator Task(WholeSnap snap)
    {
        try
        {
            if (snap._filterError is not null)
            {
                throw new SnapshotFilterException($"{snap._filterError} (snapshot '{snap._target.Name}')");
            }

            using SnapshotSession session = SnapshotSession.Open(snap._target);
            session.Write(snap._content);
            session.Complete();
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
            error = "the marker was not found (the callback returned -1)";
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
