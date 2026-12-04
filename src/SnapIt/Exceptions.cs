namespace SnapIt;

/// <summary>
/// Base class of all SnapIt exceptions. It is a closed hierarchy: only SnapIt itself can derive
/// from it, so a <c>switch</c> over its direct descendants is exhaustive.
/// </summary>
public closed class SnapItException : Exception
{
    protected SnapItException(string message) : base(message) { }
}

/// <summary>The snapshot content does not match, or the expected file is missing.</summary>
public sealed class SnapshotMismatchException : SnapItException
{
    internal SnapshotMismatchException(string message, string expectedPath, string receivedPath)
        : base(message)
    {
        ExpectedPath = expectedPath;
        ReceivedPath = receivedPath;
    }

    public string ExpectedPath { get; }

    public string ReceivedPath { get; }
}

/// <summary>A From/To marker was not found, or an index callback returned -1.</summary>
public sealed class SnapshotFilterException : SnapItException
{
    /// <param name="error">Which step failed and why, for example <c>From: the marker "x" was not found</c>.</param>
    internal SnapshotFilterException(Internal.SnapshotTarget target, string error)
        : base($"Snapshot filter failed: {target.Name}{Environment.NewLine}  {error}")
    {
    }
}

/// <summary>A configuration problem, such as a missing snapshot directory or missing test argument values.</summary>
public sealed class SnapshotConfigurationException : SnapItException
{
    internal SnapshotConfigurationException(string message) : base(message) { }
}
