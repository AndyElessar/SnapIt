namespace SnapIt;

/// <summary>
/// Returns an index into <paramref name="content"/>, or -1 when the marker is not found.
/// Used by <see cref="WholeSnap.From(IndexSelector)"/> and <see cref="WholeSnap.To(IndexSelector)"/>.
/// </summary>
public delegate int IndexSelector(ReadOnlySpan<char> content);
