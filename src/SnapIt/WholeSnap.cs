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

    /// <summary>Allows <c>await Snap(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => ((Task)this).GetAwaiter();

    public static implicit operator Task(WholeSnap snap)
    {
        try
        {
            using var session = SnapshotSession.Open(snap._target);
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
