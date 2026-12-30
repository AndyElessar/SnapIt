using System.Text;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>The diff in the failure message (design.md §9).</summary>
public class MismatchDiffTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private string ReceivedPath => Target.ReceivedPath;

    /// <summary>The failure message with \n line endings.</summary>
    private async Task<string> FailureOf(string content)
    {
        SnapshotMismatchException? error =
            await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create(content, Target));
        return error!.Message.ReplaceLineEndings("\n");
    }

    private static string Lines(string prefix, int count) =>
        string.Join('\n', Enumerable.Range(1, count).Select(number => prefix + number));

    [Test]
    public async Task Mismatch_ShowsTheDiff_AndOnlySuggestsAccept()
    {
        File.WriteAllText(Target.ExpectedPath, "a\nb\nc");

        await Assert.That(await FailureOf("a\nx\nc")).IsEqualTo($"""
            Snapshot mismatch: MyTest.Method
              expected: {Target.ExpectedPath}
              received: {ReceivedPath}
              first difference at line 2, column 1
            @@ -1,3 +1,3 @@
             a
            -b
            +x
             c
            Run `snapit accept "{ReceivedPath}"` to accept it.
            """);
    }

    [Test]
    public async Task NewSnapshot_ShowsTheContentAsAddedLines()
    {
        await Assert.That(await FailureOf("a\nb")).IsEqualTo($"""
            Snapshot expected file not found: MyTest.Method
              expected: {Target.ExpectedPath}
              received: {ReceivedPath}
            @@ -0,0 +1,2 @@
            +a
            +b
            Run `snapit accept "{ReceivedPath}"` to accept it.
            """);
    }

    [Test]
    public async Task NewSnapshot_EmptyContent_ShowsNoDiff()
    {
        await Assert.That(await FailureOf("")).IsEqualTo($"""
            Snapshot expected file not found: MyTest.Method
              expected: {Target.ExpectedPath}
              received: {ReceivedPath}
            Run `snapit accept "{ReceivedPath}"` to accept it.
            """);
    }

    [Test]
    public async Task LongDiff_IsCutAfter60Lines_AndSuggestsDiff()
    {
        // One hunk: the header, 100 removed lines and 100 added lines
        File.WriteAllText(Target.ExpectedPath, Lines("e", 100));

        string[] lines = (await FailureOf(Lines("r", 100))).Split('\n');

        await Assert.That(lines.Length).IsEqualTo(4 + 60 + 2);
        await Assert.That(lines[4]).IsEqualTo("@@ -1,100 +1,100 @@");
        await Assert.That(lines[63]).IsEqualTo("-e59");
        await Assert.That(lines[64]).IsEqualTo("... 141 more lines");
        await Assert.That(lines[65]).IsEqualTo(
            $"Run `snapit diff \"{ReceivedPath}\"` to see the full diff, and `snapit accept \"{ReceivedPath}\"` to accept it.");
    }

    [Test]
    public async Task DiffOfExactly60Lines_IsComplete()
    {
        // The header, 29 removed lines and 30 added lines
        File.WriteAllText(Target.ExpectedPath, Lines("e", 29));

        string message = await FailureOf(Lines("r", 30));

        await Assert.That(message).DoesNotContain("more line");
        await Assert.That(message).Contains("+r30\nRun `snapit accept");
    }

    [Test]
    public async Task DiffOf61Lines_SaysOneMoreLine()
    {
        File.WriteAllText(Target.ExpectedPath, Lines("e", 30));

        await Assert.That(await FailureOf(Lines("r", 30))).Contains("+r29\n... 1 more line\nRun `snapit diff");
    }

    [Test]
    public async Task FileOverOneMegabyte_ShowsNoDiff()
    {
        File.WriteAllText(Target.ExpectedPath, "a");

        await Assert.That(await FailureOf(new string('x', 1024 * 1024 + 1))).IsEqualTo($"""
            Snapshot mismatch: MyTest.Method
              expected: {Target.ExpectedPath}
              received: {ReceivedPath}
              first difference at line 1, column 1
            Run `snapit diff "{ReceivedPath}"` to see the full diff, and `snapit accept "{ReceivedPath}"` to accept it.
            """);
    }

    [Test]
    public async Task ExpectedFileOverOneMegabyte_ShowsNoDiff()
    {
        File.WriteAllText(Target.ExpectedPath, new string('x', 1024 * 1024 + 1));

        await Assert.That(await FailureOf("a")).DoesNotContain("@@");
    }

    [Test]
    public async Task ExpectedFileInUtf16_IsDecodedForTheDiff()
    {
        File.WriteAllText(Target.ExpectedPath, "中文\nb", Encoding.Unicode);

        await Assert.That(await FailureOf("中文\nx")).Contains("@@ -1,2 +1,2 @@\n 中文\n-b\n+x\n");
    }

    [Test]
    public async Task StreamedSource_ShowsTheSameDiff()
    {
        File.WriteAllText(Target.ExpectedPath, "a\nb\nc");
        SnapshotMismatchException? error = await Assert.ThrowsAsync<SnapshotMismatchException>(
            async () => await SnapFactory.Create(new StringReader("a\nx\nc"), Target));

        await Assert.That(error!.Message.ReplaceLineEndings("\n")).Contains("@@ -1,3 +1,3 @@\n a\n-b\n+x\n c\nRun `snapit accept");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TwoRunsOfOneSnapshot_AtTheSameTime_EachShowTheirOwnDiff(bool streamed)
    {
        // Two target frameworks without PerTargetFramework replace the same received file (design.md §7.4)
        File.WriteAllText(Target.ExpectedPath, "base");

        int[] wrong = await Task.WhenAll(
            Task.Run(() => RunsWithoutTheirOwnDiff("first", streamed)),
            Task.Run(() => RunsWithoutTheirOwnDiff("second", streamed)));

        await Assert.That(wrong).IsEquivalentTo(new int[] { 0, 0 }, CollectionOrdering.Matching);
    }

    /// <summary>Fails 200 times on "base" and one more line, and counts the messages without the diff of that line.</summary>
    private async Task<int> RunsWithoutTheirOwnDiff(string line, bool streamed)
    {
        string content = "base\n" + line;
        int count = 0;
        for (int run = 0; run < 200; run++)
        {
            SnapshotMismatchException? error = await Assert.ThrowsAsync<SnapshotMismatchException>(async () =>
            {
                if (streamed)
                {
                    await SnapFactory.Create(new StringReader(content), Target);
                }
                else
                {
                    await SnapFactory.Create(content, Target);
                }
            });

            if (!error!.Message.ReplaceLineEndings("\n").Contains($"@@ -1,1 +1,2 @@\n base\n+{line}\nRun `snapit accept"))
            {
                count++;
            }
        }

        return count;
    }

    [Test]
    public async Task TryAppend_FileThatCannotBeRead_AppendsNothing()
    {
        StringBuilder message = new("before");

        bool complete = MismatchDiff.TryAppend(message, expectedPath: null, Path.Combine(_dir, "missing.received.txt"));

        await Assert.That(complete).IsFalse();
        await Assert.That(message.ToString()).IsEqualTo("before");
    }
}
