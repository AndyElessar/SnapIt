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
        ReadOnlySpan<char> received = Normalize(content);
        if (!File.Exists(target.ExpectedPath))
        {
            throw Fail(target, received, hasExpected: false, line: 0, column: 0);
        }

        // The final newline is ignored on both sides (design.md §7.3)
        ReadOnlySpan<char> actual = WithoutFinalNewline(received);
        ReadOnlySpan<char> expected = WithoutFinalNewline(Normalize(File.ReadAllText(target.ExpectedPath)));
        if (actual.SequenceEqual(expected))
        {
            File.Delete(target.ReceivedPath);   // Left by an earlier failed run
            return;
        }

        // The first difference, counted in the normalized text
        int same = actual.CommonPrefixLength(expected);
        ReadOnlySpan<char> before = actual[..same];
        long line = before.Count('\n') + 1;
        long column = same - (before.LastIndexOf('\n') + 1) + 1;
        throw Fail(target, received, hasExpected: true, line, column);
    }

    /// <summary>\r\n and \r become \n. Text without \r is returned as is, without a copy.</summary>
    private static ReadOnlySpan<char> Normalize(ReadOnlySpan<char> text) =>
        text.Contains('\r') ? NormalizeToString(text) : text;

    /// <summary>\r\n and \r become \n, as a new string (for <c>Replace</c>, design.md §6.3).</summary>
    public static string NormalizeToString(ReadOnlySpan<char> text) =>
        text.Contains('\r') ? text.ToString().Replace("\r\n", "\n").Replace('\r', '\n') : text.ToString();

    private static ReadOnlySpan<char> WithoutFinalNewline(ReadOnlySpan<char> text) =>
        text.EndsWith('\n') ? text[..^1] : text;

    /// <summary>Writes the received file (through a temp file, design.md §8) and returns the failure.</summary>
    private static SnapshotMismatchException Fail(
        SnapshotTarget target, ReadOnlySpan<char> received, bool hasExpected, long line, long column)
    {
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
