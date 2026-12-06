namespace SnapIt;

/// <summary>
/// Tests one line of a snapshot in line mode. Used by <see cref="LineSnap.Exclude"/>,
/// <see cref="LineSnap.Include"/>, <see cref="LineSnap.From"/> and <see cref="LineSnap.To"/>.
/// </summary>
public delegate bool LinePredicate(ReadOnlySpan<char> line);
