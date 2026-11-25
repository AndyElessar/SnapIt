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

    internal WholeSnap(ReadOnlySpan<char> content, SnapshotTarget target)
    {
        _content = content;
        _target = target;
    }

    /// <summary>
    /// Replaces the <c>{ClassName}.{MethodName}</c> part of the file name. The parameter part is kept
    /// (design.md §7.1). Characters that are not shell-safe become <c>_</c>.
    /// </summary>
    public WholeSnap WithFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        return new(_content, _target with { BaseName = SnapshotNaming.SanitizeName(fileName) });
    }

    /// <summary>
    /// Replaces the parameter part of the file name with <c>@{name}</c>. An empty string removes the
    /// parameter part.
    /// </summary>
    public WholeSnap WithParameterName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return new(_content, _target with { Suffix = SnapshotNaming.ParameterNameSuffix(name) });
    }

    /// <summary>Allows <c>await Snap(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => ((Task)this).GetAwaiter();

    public static implicit operator Task(WholeSnap snap)
    {
        try
        {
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
}
