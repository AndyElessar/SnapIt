using SnapIt.Internal;

namespace SnapIt.Tests;

public class LineDiffTests
{
    /// <summary>One string per line: a space, <c>-</c> or <c>+</c>, then the text.</summary>
    private static string[] Edits(string expected, string received) =>
        [.. LineDiff.Compute(expected, received).Select(line => line.ToString())];

    private static string Unified(string expected, string received, int context = 3) =>
        string.Join('\n', UnifiedDiff.Format(LineDiff.Compute(expected, received), context));

    /// <summary>The numbers <paramref name="from"/>..<paramref name="to"/>, one per line.</summary>
    private static List<string> Numbers(int from, int to) =>
        [.. Enumerable.Range(from, to - from + 1).Select(number => number.ToString())];

    // ----- LineDiff.Compute -----

    [Test]
    public async Task Compute_IdenticalContent_HasOnlySameLines()
    {
        await Assert.That(Edits("a\nb", "a\nb")).IsEquivalentTo([" a", " b"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_ChangedLine_IsRemovedThenAdded()
    {
        await Assert.That(Edits("a\nb\nc", "a\nx\nc")).IsEquivalentTo([" a", "-b", "+x", " c"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_AddedLine()
    {
        await Assert.That(Edits("a\nc", "a\nb\nc")).IsEquivalentTo([" a", "+b", " c"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_RemovedLine()
    {
        await Assert.That(Edits("a\nb\nc", "a\nc")).IsEquivalentTo([" a", "-b", " c"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_ChangesAtTheStartAndTheEnd()
    {
        await Assert.That(Edits("a\nb\nc", "x\nb\ny")).IsEquivalentTo(["-a", "+x", " b", "-c", "+y"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_EmptyExpected_EveryLineIsAdded()
    {
        await Assert.That(Edits("", "a\nb")).IsEquivalentTo(["+a", "+b"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_EmptyReceived_EveryLineIsRemoved()
    {
        await Assert.That(Edits("a\nb", "")).IsEquivalentTo(["-a", "-b"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_BothEmpty_HasNoLines()
    {
        await Assert.That(Edits("", "")).IsEmpty();
    }

    [Test]
    public async Task Compute_RunOfChanges_PutsRemovedLinesBeforeAddedLines()
    {
        await Assert.That(Edits("a\nb\nc", "x\ny\nz")).IsEquivalentTo(["-a", "-b", "-c", "+x", "+y", "+z"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_NewlineStyle_IsIgnored()
    {
        await Assert.That(Edits("a\r\nb\rc", "a\nb\nc")).IsEquivalentTo([" a", " b", " c"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_FinalNewline_IsIgnored()
    {
        await Assert.That(Edits("a\nb", "a\nb\n")).IsEquivalentTo([" a", " b"], CollectionOrdering.Matching);
        await Assert.That(Edits("a\nb\r\n", "a\nb")).IsEquivalentTo([" a", " b"], CollectionOrdering.Matching);
        await Assert.That(Edits("", "\n")).IsEmpty();
    }

    [Test]
    public async Task Compute_OnlyOneFinalNewline_IsIgnored()
    {
        await Assert.That(Edits("a", "a\n\n")).IsEquivalentTo([" a", "+"], CollectionOrdering.Matching);
        await Assert.That(Edits("", "\n\n")).IsEquivalentTo(["+", "+"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_BlankLines_AreLines()
    {
        await Assert.That(Edits("a\n\nb", "a\nb")).IsEquivalentTo([" a", "-", " b"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_ComparesLinesOrdinally()
    {
        await Assert.That(Edits("a", "A")).IsEquivalentTo(["-a", "+A"], CollectionOrdering.Matching);
        await Assert.That(Edits("a", "a ")).IsEquivalentTo(["-a", "+a "], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_MyersPaperExample_HasFiveEdits()
    {
        List<DiffLine> lines = LineDiff.Compute("A\nB\nC\nA\nB\nB\nA", "C\nB\nA\nB\nA\nC");

        await Assert.That(lines.Count(line => line.Kind != DiffKind.Same)).IsEqualTo(5);
    }

    [Test]
    public async Task Compute_RandomContent_RebuildsBothSidesWithTheFewestEdits()
    {
        Random random = new(42);
        for (int run = 0; run < 500; run++)
        {
            string[] expected = RandomLines(random);
            string[] received = RandomLines(random);

            List<DiffLine> lines = LineDiff.Compute(string.Join('\n', expected), string.Join('\n', received));

            string[] rebuiltExpected = [.. lines.Where(line => line.Kind != DiffKind.Added).Select(line => line.Text)];
            string[] rebuiltReceived = [.. lines.Where(line => line.Kind != DiffKind.Removed).Select(line => line.Text)];
            int edits = lines.Count(line => line.Kind != DiffKind.Same);

            await Assert.That(rebuiltExpected).IsEquivalentTo(expected, CollectionOrdering.Matching);
            await Assert.That(rebuiltReceived).IsEquivalentTo(received, CollectionOrdering.Matching);
            await Assert.That(edits).IsEqualTo(expected.Length + received.Length - 2 * LongestCommonSubsequence(expected, received));
        }
    }

    [Test]
    public async Task Compute_EditsAtTheLimit_GiveTheShortestDiff()
    {
        // Two edits: b is removed and x is added
        string[] edits = [.. LineDiff.Compute("a\nb\nc\nd", "a\nc\nx\nd", maxEdits: 2).Select(line => line.ToString())];

        await Assert.That(edits).IsEquivalentTo([" a", "-b", " c", "+x", " d"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_MoreEditsThanTheLimit_ReplacesTheMiddleAsOneBlock()
    {
        string[] edits = [.. LineDiff.Compute("a\nb\nc\nd", "a\nc\nx\nd", maxEdits: 1).Select(line => line.ToString())];

        await Assert.That(edits).IsEquivalentTo([" a", "-b", "-c", "+c", "+x", " d"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compute_DefaultLimit_KeepsLargeDifferentContentCheap()
    {
        // Without the limit this needs several GB (design.md §11.4)
        string expected = string.Join('\n', Enumerable.Range(0, 20_000).Select(number => $"e{number}"));
        string received = string.Join('\n', Enumerable.Range(0, 20_000).Select(number => $"r{number}"));

        List<DiffLine> lines = LineDiff.Compute(expected, received);

        await Assert.That(lines.Count).IsEqualTo(40_000);
        await Assert.That(lines.Take(20_000).All(line => line.Kind == DiffKind.Removed)).IsTrue();
        await Assert.That(lines.Skip(20_000).All(line => line.Kind == DiffKind.Added)).IsTrue();
    }

    /// <summary>0 to 12 lines from a small alphabet, so equal lines are common.</summary>
    private static string[] RandomLines(Random random)
    {
        string[] lines = new string[random.Next(13)];
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = ((char)('a' + random.Next(3))).ToString();
        }

        return lines;
    }

    private static int LongestCommonSubsequence(string[] a, string[] b)
    {
        int[,] length = new int[a.Length + 1, b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                length[i, j] = a[i - 1] == b[j - 1]
                    ? length[i - 1, j - 1] + 1
                    : Math.Max(length[i - 1, j], length[i, j - 1]);
            }
        }

        return length[a.Length, b.Length];
    }

    // ----- UnifiedDiff.Format -----

    [Test]
    public async Task Format_IdenticalContent_HasNoOutput()
    {
        await Assert.That(Unified("a\nb", "a\nb")).IsEmpty();
        await Assert.That(Unified("", "")).IsEmpty();
    }

    [Test]
    public async Task Format_ChangedLine_ShowsOneHunk()
    {
        await Assert.That(Unified("a\nb\nc", "a\nx\nc")).IsEqualTo(
            """
            @@ -1,3 +1,3 @@
             a
            -b
            +x
             c
            """);
    }

    [Test]
    public async Task Format_ShowsThreeLinesOfContext()
    {
        List<string> expected = Numbers(1, 10);
        List<string> received = Numbers(1, 10);
        received[4] = "five";

        await Assert.That(Unified(string.Join('\n', expected), string.Join('\n', received))).IsEqualTo(
            """
            @@ -2,7 +2,7 @@
             2
             3
             4
            -5
            +five
             6
             7
             8
            """);
    }

    [Test]
    public async Task Format_EmptyExpected_StartsAtLineZero()
    {
        await Assert.That(Unified("", "a\nb")).IsEqualTo(
            """
            @@ -0,0 +1,2 @@
            +a
            +b
            """);
    }

    [Test]
    public async Task Format_EmptyReceived_StartsAtLineZero()
    {
        await Assert.That(Unified("a\nb", "")).IsEqualTo(
            """
            @@ -1,2 +0,0 @@
            -a
            -b
            """);
    }

    [Test]
    public async Task Format_ChangesFarApart_ShowsTwoHunks()
    {
        List<string> expected = Numbers(1, 20);
        List<string> received = Numbers(1, 20);
        received[1] = "two";
        received[17] = "eighteen";

        await Assert.That(Unified(string.Join('\n', expected), string.Join('\n', received))).IsEqualTo(
            """
            @@ -1,5 +1,5 @@
             1
            -2
            +two
             3
             4
             5
            @@ -15,6 +15,6 @@
             15
             16
             17
            -18
            +eighteen
             19
             20
            """);
    }

    [Test]
    public async Task Format_SixEqualLinesBetweenChanges_ShareAHunk()
    {
        List<string> expected = Numbers(1, 12);
        List<string> received = Numbers(1, 12);
        received[1] = "two";
        received[8] = "nine";

        await Assert.That(Unified(string.Join('\n', expected), string.Join('\n', received))).IsEqualTo(
            """
            @@ -1,12 +1,12 @@
             1
            -2
            +two
             3
             4
             5
             6
             7
             8
            -9
            +nine
             10
             11
             12
            """);
    }

    [Test]
    public async Task Format_SevenEqualLinesBetweenChanges_GiveTwoHunks()
    {
        List<string> expected = Numbers(1, 13);
        List<string> received = Numbers(1, 13);
        received[1] = "two";
        received[9] = "ten";

        await Assert.That(Unified(string.Join('\n', expected), string.Join('\n', received))).IsEqualTo(
            """
            @@ -1,5 +1,5 @@
             1
            -2
            +two
             3
             4
             5
            @@ -7,7 +7,7 @@
             7
             8
             9
            -10
            +ten
             11
             12
             13
            """);
    }

    [Test]
    public async Task Format_LaterHunk_CountsLinesOfEachSideSeparately()
    {
        List<string> expected = Numbers(1, 20);
        List<string> received = Numbers(1, 20);
        received.Insert(18, "new");   // After 18
        received.RemoveAt(1);         // 2

        await Assert.That(Unified(string.Join('\n', expected), string.Join('\n', received))).IsEqualTo(
            """
            @@ -1,5 +1,4 @@
             1
            -2
             3
             4
             5
            @@ -16,5 +15,6 @@
             16
             17
             18
            +new
             19
             20
            """);
    }

    [Test]
    public async Task Format_NoContext_ShowsOnlyChangedLines()
    {
        await Assert.That(Unified("a\nb\nc", "a\nx\nc", context: 0)).IsEqualTo(
            """
            @@ -2,1 +2,1 @@
            -b
            +x
            """);
    }

    [Test]
    public async Task Format_SideWithoutLines_StartsAtTheLineBeforeTheHunk()
    {
        await Assert.That(Unified("a\nc", "a\nb\nc", context: 0)).IsEqualTo(
            """
            @@ -1,0 +2,1 @@
            +b
            """);
        await Assert.That(Unified("a\nb\nc", "a\nc", context: 0)).IsEqualTo(
            """
            @@ -2,1 +1,0 @@
            -b
            """);
    }

    [Test]
    public async Task Format_BlankLine_KeepsItsPrefix()
    {
        await Assert.That(Unified("a\n\nb", "a\nb")).IsEqualTo("@@ -1,3 +1,2 @@\n a\n-\n b");
    }
}
