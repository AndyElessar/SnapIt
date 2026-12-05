namespace SnapIt.Internal;

/// <summary>
/// What kind of snapshot an entry point creates (design.md §7.1): <c>Snap</c> and <c>SnapLines</c>
/// write <c>.txt</c> files, <c>SnapJson</c> writes <c>.json</c> and <c>SnapBinary</c> writes <c>.bin</c>.
/// </summary>
internal enum SnapshotFormat
{
    Text,
    Json,
    Binary,
}
