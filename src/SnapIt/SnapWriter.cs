namespace SnapIt;

/// <summary>
/// Writes <paramref name="value"/> as text for <c>Snap(value, writer)</c> (design.md §5.4). The writer
/// formats with the invariant culture, and the current culture is invariant while this runs.
/// </summary>
public delegate void SnapWriter<in T>(TextWriter writer, T value);
