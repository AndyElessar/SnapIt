using System.Text;

namespace SnapIt.Tool;

/// <summary>
/// Shows where two binary snapshots first differ (design.md §11.2): the lengths, the offset and a
/// hex dump of the rows around it from each side. Not a full binary diff.
/// </summary>
internal static class BinaryDiff
{
    private const int RowLength = 16;

    /// <returns>Whether the two files differ; a new snapshot always does.</returns>
    public static bool Write(SnapshotPair pair, StyledWriter writer)
    {
        byte[] received = File.ReadAllBytes(pair.ReceivedPath);
        if (!File.Exists(pair.ExpectedPath))
        {
            writer.Line($"--- expected: {pair.ExpectedPath} (new snapshot)", StyledWriter.Bold);
            writer.Line($"+++ received: {pair.ReceivedPath} ({received.Length} bytes)", StyledWriter.Bold);
            return true;
        }

        byte[] expected = File.ReadAllBytes(pair.ExpectedPath);
        writer.Line($"--- expected: {pair.ExpectedPath} ({expected.Length} bytes)", StyledWriter.Bold);
        writer.Line($"+++ received: {pair.ReceivedPath} ({received.Length} bytes)", StyledWriter.Bold);

        int offset = expected.AsSpan().CommonPrefixLength(received);
        if (offset == expected.Length && offset == received.Length)
        {
            writer.Line("identical");
            return false;
        }

        writer.Line($"first difference at offset 0x{offset:X}");
        writer.Line("expected:");
        Dump(expected, offset, writer);
        writer.Line("received:");
        Dump(received, offset, writer);
        return true;
    }

    /// <summary>The row that holds <paramref name="offset"/>, and the rows before and after it.</summary>
    private static void Dump(ReadOnlySpan<byte> bytes, int offset, StyledWriter writer)
    {
        if (bytes.IsEmpty)
        {
            writer.Line("  (empty)");
            return;
        }

        int row = offset / RowLength;
        int first = Math.Max(0, row - 1) * RowLength;
        int last = (row + 1) * RowLength;
        for (int start = first; start <= last && start < bytes.Length; start += RowLength)
        {
            StringBuilder hex = new();
            StringBuilder text = new();
            foreach (byte value in bytes[start..Math.Min(bytes.Length, start + RowLength)])
            {
                hex.Append(hex.Length == 0 ? "" : " ").Append(value.ToString("X2"));
                text.Append(value is >= 0x20 and < 0x7F ? (char)value : '.');
            }

            writer.Line($"  {start:X8}  {hex,-(RowLength * 3 - 1)}  |{text}|");
        }
    }
}
