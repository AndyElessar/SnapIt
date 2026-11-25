namespace SnapIt;

/// <summary>Entry point for snapshot tests. Intended to be used via <c>using static SnapIt.Snapshot;</c>.</summary>
public static class Snapshot
{
    /// <summary>Creates a snapshot of a string.</summary>
    /// <remarks>
    /// Calls are intercepted by the SnapIt source generator. If this body runs, the generator is not enabled.
    /// </remarks>
    public static WholeSnap Snap(string value) => throw NotIntercepted();

    private static InvalidOperationException NotIntercepted() =>
        new("Snap() was not intercepted. Make sure the SnapIt source generator is enabled for this project.");
}
