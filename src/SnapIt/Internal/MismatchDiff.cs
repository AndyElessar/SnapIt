using System.Text;

namespace SnapIt.Internal;

/// <summary>The diff in the failure message of a text snapshot (design.md §9).</summary>
internal static class MismatchDiff
{
    public const int MaxLines = 60;
    public const long MaxFileBytes = 1024 * 1024;

    /// <summary>
    /// Appends the unified diff of the two files, at most <see cref="MaxLines"/> lines of it.
    /// <paramref name="expectedPath"/> is null for a new snapshot, which shows as added lines.
    /// </summary>
    /// <returns>
    /// Whether the message now has the complete diff. False when it was cut, when a file is larger
    /// than <see cref="MaxFileBytes"/>, or when a file cannot be read; the last two append nothing.
    /// </returns>
    public static bool TryAppend(StringBuilder message, string? expectedPath, string receivedPath)
    {
        string expected;
        string received;
        try
        {
            if (new FileInfo(receivedPath).Length > MaxFileBytes ||
                (expectedPath is not null && new FileInfo(expectedPath).Length > MaxFileBytes))
            {
                return false;
            }

            // ReadAllText detects the same byte order marks as ExpectedComparer
            expected = expectedPath is null ? "" : File.ReadAllText(expectedPath);
            received = File.ReadAllText(receivedPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;   // The diff is extra: the mismatch itself is still reported
        }

        int count = 0;
        foreach (string line in UnifiedDiff.Format(LineDiff.Compute(expected, received)))
        {
            if (count < MaxLines)
            {
                message.AppendLine(line);
            }

            count++;
        }

        if (count <= MaxLines)
        {
            return true;
        }

        int more = count - MaxLines;
        message.AppendLine($"... {more} more {(more == 1 ? "line" : "lines")}");
        return false;
    }
}
