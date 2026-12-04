namespace SnapIt.Internal;

/// <summary>
/// Compares content that is already in memory with the expected file (design.md §8). A match
/// creates no file; the received file is only written on a mismatch. Gives the same result and
/// message as the streamed <see cref="SnapshotSession"/>.
/// </summary>
internal static class InMemoryComparison
{
    /// <summary>Compares; call <see cref="SnapshotSession.Prepare"/> first.</summary>
    public static void Run(SnapshotTarget target, ReadOnlySpan<char> content)
    {
        using ExpectedComparer? expected = ExpectedComparer.Open(target.ExpectedPath);
        if (expected is null)
        {
            throw Fail(target, content, hasExpected: false, line: 0, column: 0);
        }

        expected.Append(content);
        if (expected.Complete())
        {
            ReceivedFiles.Delete(target);   // Left by an earlier failed run
            return;
        }

        (long line, long column) = Position(content, expected.Matched);
        throw Fail(target, content, hasExpected: true, line, column);
    }

    /// <summary>\r\n and \r become \n, as a new string (for <c>Replace</c>, design.md §6.3).</summary>
    public static string NormalizeToString(ReadOnlySpan<char> text) =>
        text.Contains('\r') ? text.ToString().Replace("\r\n", "\n").Replace('\r', '\n') : text.ToString();

    /// <summary>
    /// The line and column after <paramref name="matched"/> normalized chars of the content: where
    /// the first difference is. Only worked out on a mismatch.
    /// </summary>
    private static (long Line, long Column) Position(ReadOnlySpan<char> content, long matched)
    {
        long line = 1;
        long column = 1;
        for (int i = 0; matched > 0 && i < content.Length; i++, matched--)
        {
            char c = content[i];
            if (c == '\r' && i + 1 < content.Length && content[i + 1] == '\n')
            {
                i++;   // \r\n is one char
            }

            if (c is '\r' or '\n')
            {
                line++;
                column = 1;
            }
            else
            {
                column++;
            }
        }

        return (line, column);
    }

    /// <summary>Writes the normalized content as the received file (through a temp file, design.md §8) and returns the failure.</summary>
    private static SnapshotMismatchException Fail(
        SnapshotTarget target, ReadOnlySpan<char> content, bool hasExpected, long line, long column)
    {
        ReadOnlySpan<char> received = content.Contains('\r') ? NormalizeToString(content) : content;
        string tempPath = SnapshotSession.NewTempPath();
        try
        {
            using (StreamWriter writer = new(tempPath, append: false, SnapshotSession.Utf8NoBom))
            {
                writer.Write(received);
            }
        }
        catch
        {
            File.Delete(tempPath);
            throw;
        }

        SnapshotSession.MoveToReceived(tempPath, target);
        return SnapshotSession.Mismatch(target, hasExpected, line, column);
    }
}
