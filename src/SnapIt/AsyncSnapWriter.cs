namespace SnapIt;

/// <summary>
/// Writes <paramref name="value"/> as text asynchronously for <c>Snap(value, writer)</c>
/// (design.md §5.4). It runs when the snapshot runs. The writer formats with the invariant culture,
/// and the current culture is invariant while this runs. The token is the one from
/// <c>WithCancellation</c>.
/// </summary>
public delegate Task AsyncSnapWriter<in T>(TextWriter writer, T value, CancellationToken cancellationToken);
