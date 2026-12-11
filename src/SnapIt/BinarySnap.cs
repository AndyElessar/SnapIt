using System.Runtime.CompilerServices;
using SnapIt.Internal;

namespace SnapIt;

/// <summary>
/// A binary snapshot: the bytes are compared with the expected file as they are (design.md §6.4).
/// The comparison runs when it is implicitly converted to <see cref="Task"/>.
/// </summary>
public readonly ref struct BinarySnap
{
    private readonly ReadOnlySpan<byte> _content;
    private readonly SnapshotTarget _target;

    internal BinarySnap(ReadOnlySpan<byte> content, SnapshotTarget target)
    {
        _content = content;
        _target = target;
    }

    /// <inheritdoc cref="WholeSnap.WithName"/>
    public BinarySnap WithName(string name) => new(_content, _target.WithName(name));

    /// <inheritdoc cref="WholeSnap.WithCaseName"/>
    public BinarySnap WithCaseName(string name) => new(_content, _target.WithCaseName(name));

    /// <inheritdoc cref="WholeSnap.WithExtension"/>
    public BinarySnap WithExtension(string extension) => new(_content, _target.WithExtension(extension));

    /// <inheritdoc cref="WholeSnap.PerTargetFramework"/>
    public BinarySnap PerTargetFramework(bool enabled = true) => new(_content, _target.WithVariant(SnapshotVariants.TargetFramework, enabled));

    /// <inheritdoc cref="WholeSnap.PerOperatingSystem"/>
    public BinarySnap PerOperatingSystem(bool enabled = true) => new(_content, _target.WithVariant(SnapshotVariants.OperatingSystem, enabled));

    /// <inheritdoc cref="WholeSnap.PerArchitecture"/>
    public BinarySnap PerArchitecture(bool enabled = true) => new(_content, _target.WithVariant(SnapshotVariants.Architecture, enabled));

    /// <summary>Allows <c>await SnapBinary(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => ((Task)this).GetAwaiter();

    public static implicit operator Task(BinarySnap snap)
    {
        try
        {
            SnapshotSession.Prepare(snap._target);
            BinaryComparison.Run(snap._target, snap._content);
            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            return Task.FromException(ex);
        }
    }
}
