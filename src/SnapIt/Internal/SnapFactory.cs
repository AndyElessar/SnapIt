using System.ComponentModel;

namespace SnapIt.Internal;

/// <summary>Creates snapshot builders for intercepted <c>Snap(...)</c> calls.</summary>
/// <remarks>Used by generated code. Not intended to be called by users directly.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class SnapFactory
{
    public static WholeSnap Create(ReadOnlySpan<char> value, SnapshotTarget target) => new(value, target);
}
