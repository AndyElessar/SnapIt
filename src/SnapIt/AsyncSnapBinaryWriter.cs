namespace SnapIt;

/// <summary>
/// Writes <paramref name="value"/> as bytes asynchronously for <c>SnapBinary(value, writer)</c>
/// (design.md §6.4). It runs when the snapshot runs. Each write waits until the comparison has
/// caught up, so memory stays bounded. The token is the one from <c>WithCancellation</c>.
/// </summary>
public delegate Task AsyncSnapBinaryWriter<in T>(Stream stream, T value, CancellationToken cancellationToken);
