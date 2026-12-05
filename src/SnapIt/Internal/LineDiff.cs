namespace SnapIt.Internal;

internal enum DiffKind
{
    Same,
    Removed,
    Added,
}

/// <summary>One line of a diff: in both sides, only in expected (removed) or only in received (added).</summary>
internal readonly record struct DiffLine(DiffKind Kind, string Text)
{
    public char Prefix => Kind switch
    {
        DiffKind.Removed => '-',
        DiffKind.Added => '+',
        _ => ' ',
    };

    /// <summary>The line as a unified diff shows it: the prefix, then the text.</summary>
    public override string ToString() => Prefix + Text;
}

/// <summary>A line-based Myers diff (design.md §11.4).</summary>
internal static class LineDiff
{
    /// <summary>The search keeps one array per edit, so 1000 edits need about 4 MB (design.md §11.4).</summary>
    public const int DefaultMaxEdits = 1000;

    /// <summary>
    /// Every line of both sides in order, with the fewest removed and added lines. Newline style
    /// and one final newline are ignored, as in the comparison itself (design.md §7.3).
    /// </summary>
    /// <remarks>
    /// With more than <paramref name="maxEdits"/> removed and added lines, the result is not the
    /// shortest: the lines between the equal start and the equal end are all removed, then all added.
    /// </remarks>
    public static List<DiffLine> Compute(
        ReadOnlySpan<char> expected, ReadOnlySpan<char> received, int maxEdits = DefaultMaxEdits)
    {
        string[] a = SplitLines(expected);
        string[] b = SplitLines(received);

        // Equal lines at both ends need no search
        int prefix = 0;
        while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix])
        {
            prefix++;
        }

        int suffix = 0;
        while (suffix < a.Length - prefix && suffix < b.Length - prefix && a[^(suffix + 1)] == b[^(suffix + 1)])
        {
            suffix++;
        }

        List<DiffLine> lines = new(Math.Max(a.Length, b.Length));
        AddAll(lines, a.AsSpan(0, prefix), DiffKind.Same);
        AddMiddle(lines, a.AsSpan(prefix..^suffix), b.AsSpan(prefix..^suffix), maxEdits);
        AddAll(lines, a.AsSpan(a.Length - suffix), DiffKind.Same);
        return lines;
    }

    private static string[] SplitLines(ReadOnlySpan<char> text)
    {
        List<string> lines = [];
        LineSplitter splitter = new(text, LineSplitter.DefaultSeparators);
        while (splitter.TryNext(out ReadOnlySpan<char> line))
        {
            lines.Add(line.ToString());
        }

        // "\n" is equal to "" when the final newline is ignored
        return lines is [""] ? [] : [.. lines];
    }

    private static void AddAll(List<DiffLine> lines, ReadOnlySpan<string> texts, DiffKind kind)
    {
        foreach (string text in texts)
        {
            lines.Add(new DiffLine(kind, text));
        }
    }

    /// <summary>
    /// Myers' O(ND) algorithm. Diagonal k holds the points with x - y = k, where x counts lines of
    /// <paramref name="a"/> and y lines of <paramref name="b"/>. Round d finds, for each diagonal,
    /// the furthest x that d edits can reach; the first round that reaches the end has the fewest edits.
    /// The search stops after round <paramref name="maxEdits"/>, because the rounds are kept in memory.
    /// </summary>
    private static void AddMiddle(List<DiffLine> lines, ReadOnlySpan<string> a, ReadOnlySpan<string> b, int maxEdits)
    {
        int max = a.Length + b.Length;
        int[] furthest = new int[2 * max + 2];   // Furthest x on diagonal k, at index max + k
        List<int[]> rounds = [];                 // Round d: diagonals -d..d, at index d + k

        bool done = false;
        for (int d = 0; !done; d++)
        {
            if (d > maxEdits)
            {
                AddAll(lines, a, DiffKind.Removed);
                AddAll(lines, b, DiffKind.Added);
                return;
            }

            for (int k = -d; k <= d && !done; k += 2)
            {
                int x = ComesFromAbove(furthest, max, d, k) ? furthest[max + k + 1] : furthest[max + k - 1] + 1;
                int y = x - k;
                while (x < a.Length && y < b.Length && a[x] == b[y])
                {
                    x++;
                    y++;
                }

                furthest[max + k] = x;
                done = x >= a.Length && y >= b.Length;
            }

            rounds.Add(furthest[(max - d)..(max + d + 1)]);
        }

        // Walk back from the end, one round at a time. This gives the lines in reverse order
        List<DiffLine> reversed = [];
        int endX = a.Length;
        int endY = b.Length;
        for (int d = rounds.Count - 1; d > 0; d--)
        {
            int k = endX - endY;
            int[] previous = rounds[d - 1];
            int previousK = ComesFromAbove(previous, d - 1, d, k) ? k + 1 : k - 1;
            int previousX = previous[d - 1 + previousK];
            int previousY = previousX - previousK;

            while (endX > previousX && endY > previousY)
            {
                reversed.Add(new DiffLine(DiffKind.Same, a[--endX]));
                endY--;
            }

            reversed.Add(endX == previousX
                ? new DiffLine(DiffKind.Added, b[--endY])
                : new DiffLine(DiffKind.Removed, a[--endX]));
        }

        while (endX > 0)
        {
            reversed.Add(new DiffLine(DiffKind.Same, a[--endX]));
        }

        // In a run of changes, removed lines go first and added lines wait until the run ends
        List<DiffLine> added = [];
        for (int i = reversed.Count - 1; i >= 0; i--)
        {
            DiffLine line = reversed[i];
            if (line.Kind == DiffKind.Added)
            {
                added.Add(line);
                continue;
            }

            if (line.Kind == DiffKind.Same)
            {
                lines.AddRange(added);
                added.Clear();
            }

            lines.Add(line);
        }

        lines.AddRange(added);
    }

    /// <summary>
    /// Whether the best way to diagonal <paramref name="k"/> in round <paramref name="d"/> is down
    /// from diagonal k + 1 (an added line) and not right from diagonal k - 1 (a removed line).
    /// <paramref name="furthest"/> holds diagonal k at index <paramref name="offset"/> + k.
    /// </summary>
    private static bool ComesFromAbove(int[] furthest, int offset, int d, int k) =>
        k == -d || (k != d && furthest[offset + k - 1] < furthest[offset + k + 1]);
}
