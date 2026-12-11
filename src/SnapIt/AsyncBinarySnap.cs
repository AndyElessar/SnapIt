using System.Runtime.CompilerServices;
using SnapIt.Internal;

namespace SnapIt;

/// <summary>
/// A binary snapshot of an asynchronous source: a <see cref="Stream"/>, a pipe, asynchronous
/// fragments or an asynchronous writer (design.md §6.4). The source is read, compared and disposed
/// when the snapshot is converted to <see cref="Task"/>. Each method returns a new builder.
/// </summary>
public readonly struct AsyncBinarySnap
{
    private readonly AsyncBinaryState? _state;

    internal AsyncBinarySnap(AsyncBinaryState state) => _state = state;

    /// <summary>The recorded settings; missing only for <c>default(AsyncBinarySnap)</c>.</summary>
    private AsyncBinaryState State => _state
        ?? throw new InvalidOperationException("This snapshot was not created by SnapBinary(...). Do not use default(AsyncBinarySnap).");

    /// <inheritdoc cref="WholeSnap.WithName"/>
    public AsyncBinarySnap WithName(string name) => new(State with { Target = State.Target.WithName(name) });

    /// <inheritdoc cref="WholeSnap.WithCaseName"/>
    public AsyncBinarySnap WithCaseName(string name) => new(State with { Target = State.Target.WithCaseName(name) });

    /// <inheritdoc cref="WholeSnap.WithExtension"/>
    public AsyncBinarySnap WithExtension(string extension) => new(State with { Target = State.Target.WithExtension(extension) });

    /// <inheritdoc cref="WholeSnap.PerTargetFramework"/>
    public AsyncBinarySnap PerTargetFramework(bool enabled = true) => new(State with { Target = State.Target.WithVariant(SnapshotVariants.TargetFramework, enabled) });

    /// <inheritdoc cref="WholeSnap.PerOperatingSystem"/>
    public AsyncBinarySnap PerOperatingSystem(bool enabled = true) => new(State with { Target = State.Target.WithVariant(SnapshotVariants.OperatingSystem, enabled) });

    /// <inheritdoc cref="WholeSnap.PerArchitecture"/>
    public AsyncBinarySnap PerArchitecture(bool enabled = true) => new(State with { Target = State.Target.WithVariant(SnapshotVariants.Architecture, enabled) });

    /// <summary>Cancels reading the stream.</summary>
    public AsyncBinarySnap WithCancellation(CancellationToken cancellationToken) =>
        new(State with { CancellationToken = cancellationToken });

    /// <summary>Allows <c>await SnapBinary(...)</c> in async test methods.</summary>
    public TaskAwaiter GetAwaiter() => ((Task)this).GetAwaiter();

    public static implicit operator Task(AsyncBinarySnap snap)
    {
        AsyncBinaryState state = snap.State;
        return BinaryComparison.RunAsync(state.Target, state.Source, state.CancellationToken);
    }
}

/// <summary>Settings recorded by <see cref="AsyncBinarySnap"/>.</summary>
internal sealed record AsyncBinaryState(Stream Source, SnapshotTarget Target, CancellationToken CancellationToken);
