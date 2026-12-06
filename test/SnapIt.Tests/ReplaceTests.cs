using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>Replace in whole and line mode, for synchronous and asynchronous sources (design.md §6.3).</summary>
public partial class ReplaceTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private async Task<string> Received(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllText(Target.ReceivedPath);
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits { get; }

    [GeneratedRegex(@"(?<y>\d{4})-\d{2}-\d{2}")]
    private static partial Regex Date { get; }

    [GeneratedRegex(@"(?m)\d$")]
    private static partial Regex DigitAtLineEnd { get; }

    [GeneratedRegex(@"(?m)\d+$")]
    private static partial Regex NumberAtLineEnd { get; }

    [GeneratedRegex(@"start\n.*\nend")]
    private static partial Regex Block { get; }

    [GeneratedRegex(@"a\nb")]
    private static partial Regex TwoLines { get; }

    /// <summary>Catastrophic backtracking with a 1 ms timeout: matching "aaa…b" times out.</summary>
    [GeneratedRegex("(a+)+$", RegexOptions.None, matchTimeoutMilliseconds: 1)]
    private static partial Regex Slow { get; }

    private static readonly string SlowInput = new string('a', 40) + "b";

    // Whole mode

    [Test]
    public async Task Regex_ReplacesEveryMatch()
    {
        string received = await Received(() => SnapFactory.Create("id 12, id 345", Target).Replace(Digits, "<n>"));

        await Assert.That(received).IsEqualTo("id <n>, id <n>");
    }

    [Test]
    public async Task Regex_SupportsSubstitutions()
    {
        string received = await Received(() =>
            SnapFactory.Create("2026-11-28", Target).Replace(Date,"${y}-XX-XX $$"));

        await Assert.That(received).IsEqualTo("2026-XX-XX $");
    }

    [Test]
    public async Task Text_ReplacesOrdinally()
    {
        string received = await Received(() => SnapFactory.Create(@"C:\Users\Me\a, c:\users\me\b", Target).Replace(@"C:\Users\Me", "<home>"));

        await Assert.That(received).IsEqualTo(@"<home>\a, c:\users\me\b");
    }

    [Test]
    public async Task NoMatch_IsNotAnError()
    {
        string received = await Received(() => SnapFactory.Create("no digits", Target).Replace(Digits, "<n>").Replace("x", "y"));

        await Assert.That(received).IsEqualTo("no digits");
    }

    [Test]
    public async Task LineEndings_AreNormalizedBeforeMatching()
    {
        string received = await Received(() => SnapFactory.Create("a 1\r\nb 2\rc 3", Target)
            .Replace(DigitAtLineEnd, "<n>")
            .Replace("b <n>\nc", "B\nC")
            .Replace("\r\n", "|"));   // The text is normalized too, so it matches the \n left by the normalization

        await Assert.That(received).IsEqualTo("a <n>|B|C <n>");
    }

    [Test]
    public async Task Matches_MaySpanLines()
    {
        string received = await Received(() => SnapFactory.Create("start\nnoise\nend", Target).Replace(Block, "<block>"));

        await Assert.That(received).IsEqualTo("<block>");
    }

    [Test]
    public async Task MarkersAfterReplace_SeeTheReplacedContent()
    {
        string received = await Received(() => SnapFactory.Create("x 1 [a 2] y", Target).Replace(Digits, "#").From("[a #").To("]"));

        await Assert.That(received).IsEqualTo("[a #]");
    }

    [Test]
    public async Task ReplaceAfterMarkers_OnlyChangesWhatIsKept()
    {
        string received = await Received(() => SnapFactory.Create("1 [2] 3", Target).From("[").To("]").Replace(Digits, "#"));

        await Assert.That(received).IsEqualTo("[#]");
    }

    [Test]
    public async Task ReplaceAfterAFilterError_IsSkipped()
    {
        // The slow regex would time out if it ran
        await Assert.ThrowsAsync<SnapshotFilterException>(() =>
            SnapFactory.Create(SlowInput, Target).From("missing").Replace(Slow, "x"));
    }

    [Test]
    public async Task RegexExceptions_AreNotWrapped_AndThrownAtOnceForSynchronousSources()
    {
        await Assert.That(() => { _ = SnapFactory.Create(SlowInput, Target).Replace(Slow, "x"); })
            .Throws<RegexMatchTimeoutException>();
    }

    [Test]
    public async Task InvalidArguments_Throw()
    {
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).Replace((Regex)null!, "x"); }).Throws<ArgumentNullException>();
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).Replace(Digits, (string)null!); }).Throws<ArgumentNullException>();
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).Replace(Digits, (MatchEvaluator)null!); }).Throws<ArgumentNullException>();
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).Replace("", "y"); }).Throws<ArgumentException>();
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).Replace((string)null!, "y"); }).Throws<ArgumentException>();
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).Replace("x", null!); }).Throws<ArgumentNullException>();
    }

    // Line mode

    [Test]
    public async Task LineMode_ReplacesEachLine_AndLaterFiltersSeeTheResult()
    {
        string received = await Received(() => SnapFactory.Create("a 1\nb 2\nc 3", Target)
            .Split()
            .Replace(Digits, "#")
            .Exclude(l => l.SequenceEqual("b #")));

        await Assert.That(received).IsEqualTo("a #\nc #\n");
    }

    [Test]
    public async Task LineMode_FiltersBeforeReplace_SeeTheOriginalLine()
    {
        string received = await Received(() => SnapFactory.Create("a 1\nb 2\nc 3", Target)
            .Split()
            .From(l => l.EndsWith("2"))
            .Replace("b", "B"));

        await Assert.That(received).IsEqualTo("B 2\nc 3\n");
    }

    [Test]
    public async Task LineMode_NeverMatchesAcrossLines()
    {
        string received = await Received(() => SnapFactory.Create("a\nb", Target).Split().Replace(TwoLines, "x").Replace("a\nb", "y"));

        await Assert.That(received).IsEqualTo("a\nb\n");
    }

    [Test]
    public async Task LineMode_ReplacementWithNewline_IsNotSplitAgain()
    {
        string received = await Received(() => SnapFactory.Create("a\nb", Target)
            .Split()
            .Replace("a", "x\ny")
            .Exclude(l => l.SequenceEqual("y")));   // "x\ny" is still one line

        await Assert.That(received).IsEqualTo("x\ny\nb\n");
    }

    [Test]
    public async Task WholeModeReplaceBeforeSplit_IsAppliedFirst()
    {
        string received = await Received(() => SnapFactory.Create("a\nb\nc", Target).Replace("a\nb", "ab").Split().Exclude(l => l.SequenceEqual("c")));

        await Assert.That(received).IsEqualTo("ab\n");
    }

    [Test]
    public async Task LineMode_InvalidArguments_Throw()
    {
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).Split().Replace((Regex)null!, "x"); }).Throws<ArgumentNullException>();
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).Split().Replace("", "y"); }).Throws<ArgumentException>();
    }

    // Asynchronous sources

    [Test]
    public async Task Async_WholeMode_GivesTheSameResultAsSynchronous()
    {
        const string content = "a 1\r\nb 22 [3]\r\nc";

        string sync = await Received(() => SnapFactory.Create(content, Target)
            .Replace(NumberAtLineEnd, "<end>").Replace(Digits, "#").From("b").To("]"));
        File.Delete(Target.ReceivedPath);

        string async = await Received(() => SnapFactory.Create(Produce(content), Target)
            .Replace(NumberAtLineEnd, "<end>").Replace(Digits, "#").From("b").To("]"));

        await Assert.That(async).IsEqualTo(sync);
        await Assert.That(async).IsEqualTo("b # [#]");
    }

    [Test]
    public async Task Async_MarkersBeforeReplace_RunInCallOrder()
    {
        string received = await Received(() => SnapFactory.Create(Produce("1 [2] 3"), Target).From("[").Replace(Digits, "#").To("]"));

        await Assert.That(received).IsEqualTo("[#]");
    }

    [Test]
    public async Task Async_LineMode_ReplacesEachLine()
    {
        string received = await Received(() => SnapFactory.Create(new StringReader("a 1\r\nb 2"), Target)
            .Split()
            .Replace(Digits, "#")
            .Replace("b", "B"));

        await Assert.That(received).IsEqualTo("a #\nB #\n");
    }

    [Test]
    public async Task Async_RegexExceptions_FaultTheTask()
    {
        Task snap = SnapFactory.Create(new StringReader(SlowInput), Target).Replace(Slow, "x");

        await Assert.ThrowsAsync<RegexMatchTimeoutException>(() => snap);
    }

    [Test]
    public async Task Async_InvalidArguments_Throw()
    {
        await Assert.That(() => SnapFactory.Create(new StringReader("x"), Target).Replace((Regex)null!, "x")).Throws<ArgumentNullException>();
        await Assert.That(() => SnapFactory.Create(new StringReader("x"), Target).Split().Replace("", "y")).Throws<ArgumentException>();
    }

    // MatchEvaluator

    private static string Doubled(Match match) => (int.Parse(match.Value) * 2).ToString();

    [Test]
    public async Task Evaluator_ComputesEachReplacement_InEveryMode()
    {
        const string content = "a 1\r\nb 21";

        string whole = await Received(() => SnapFactory.Create(content, Target).Replace(Digits, Doubled));
        string lines = await Received(() => SnapFactory.Create(content, Target).Split().Replace(Digits, Doubled));
        string asyncWhole = await Received(() => SnapFactory.Create(Produce(content), Target).Replace(Digits, Doubled));
        string asyncLines = await Received(() => SnapFactory.Create(Produce(content), Target).Split().Replace(Digits, Doubled));

        // Line mode ends every line with \n, also the last one (design.md §6.2)
        await Assert.That(whole).IsEqualTo("a 2\nb 42");
        await Assert.That(lines).IsEqualTo(whole + "\n");
        await Assert.That(asyncWhole).IsEqualTo(whole);
        await Assert.That(asyncLines).IsEqualTo(whole + "\n");
    }

    [Test]
    public async Task Evaluator_Null_Throws_InEveryMode()
    {
        MatchEvaluator evaluator = null!;

        await Assert.That(() => { _ = SnapFactory.Create("x", Target).Split().Replace(Digits, evaluator); }).Throws<ArgumentNullException>();
        await Assert.That(() => SnapFactory.Create(new StringReader("x"), Target).Replace(Digits, evaluator)).Throws<ArgumentNullException>();
        await Assert.That(() => SnapFactory.Create(new StringReader("x"), Target).Split().Replace(Digits, evaluator)).Throws<ArgumentNullException>();
    }

    // Replacement: one set of scrubbers for every builder

    // The evaluator comes first: after Digits -> "#" it would have nothing to match
    private static readonly Replacement[] Scrub = [new(DigitAtLineEnd, m => $"<{m.Value}>"), new(Digits, "#"), new("b", "B")];

    [Test]
    public async Task Replacements_GiveTheSameResultAsSeparateCalls_InEveryMode()
    {
        const string content = "a 1\r\nb 21";

        string chained = await Received(() =>
            SnapFactory.Create(content, Target).Replace(DigitAtLineEnd, m => $"<{m.Value}>").Replace(Digits, "#").Replace("b", "B"));
        string whole = await Received(() => SnapFactory.Create(content, Target).Replace(Scrub));
        string lines = await Received(() => SnapFactory.Create(content, Target).Split().Replace(Scrub));
        string asyncWhole = await Received(() => SnapFactory.Create(Produce(content), Target).Replace(Scrub));
        string asyncLines = await Received(() => SnapFactory.Create(Produce(content), Target).Split().Replace(Scrub));

        await Assert.That(chained).IsEqualTo("a <#>\nB #<#>");
        await Assert.That(whole).IsEqualTo(chained);
        await Assert.That(lines).IsEqualTo(chained + "\n");
        await Assert.That(asyncWhole).IsEqualTo(chained);
        await Assert.That(asyncLines).IsEqualTo(chained + "\n");
    }

    [Test]
    public async Task Replacements_RunInOrder_AndCanBeListedInline()
    {
        string received = await Received(() =>
            SnapFactory.Create("a 1", Target).Replace(new Replacement("a", "1"), new Replacement(Digits, "#")));

        await Assert.That(received).IsEqualTo("# #");
    }

    [Test]
    public async Task Replacement_InWholeMode_NormalizesLineEndingsLikeReplace()
    {
        string received = await Received(() => SnapFactory.Create("a\r\nb", Target).Replace(new Replacement("a\r\nb", "x")));

        await Assert.That(received).IsEqualTo("x");
    }

    [Test]
    public async Task Replacements_Empty_ChangeNothing()
    {
        string received = await Received(() => SnapFactory.Create("a 1", Target).Replace(ReadOnlySpan<Replacement>.Empty));

        await Assert.That(received).IsEqualTo("a 1");
    }

    [Test]
    public async Task Replacement_InvalidArguments_Throw()
    {
        await Assert.That(() => new Replacement((Regex)null!, "x")).Throws<ArgumentNullException>();
        await Assert.That(() => new Replacement(Digits, (string)null!)).Throws<ArgumentNullException>();
        await Assert.That(() => new Replacement(Digits, (MatchEvaluator)null!)).Throws<ArgumentNullException>();
        await Assert.That(() => new Replacement("", "y")).Throws<ArgumentException>();
        await Assert.That(() => new Replacement("x", null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task Replacements_WithANullElement_Throw_InEveryMode()
    {
        Replacement[] withNull = [new("a", "b"), null!];

        await Assert.That(() => { _ = SnapFactory.Create("x", Target).Replace(withNull); }).Throws<ArgumentNullException>();
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).Split().Replace(withNull); }).Throws<ArgumentNullException>();
        await Assert.That(() => SnapFactory.Create(new StringReader("x"), Target).Replace(withNull)).Throws<ArgumentNullException>();
        await Assert.That(() => SnapFactory.Create(new StringReader("x"), Target).Split().Replace(withNull)).Throws<ArgumentNullException>();
    }

    private static async IAsyncEnumerable<string> Produce(string text, [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (char[] chunk in text.Chunk(2))
        {
            await Task.Yield();
            yield return new string(chunk);
        }
    }
}
