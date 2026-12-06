using SnapIt.Internal;

namespace SnapIt.Tests;

public class LineSplitterTests
{
    private static string[] Split(string content, params string[] separators)
    {
        LineSplitter splitter = new(content, separators.Length == 0 ? LineSplitter.DefaultSeparators : [.. separators]);
        List<string> lines = [];
        while (splitter.TryNext(out ReadOnlySpan<char> line))
        {
            lines.Add(line.ToString());
        }

        return [.. lines];
    }

    [Test]
    public async Task Default_SplitsOnCrLfLfAndCr()
    {
        await Assert.That(Split("a\r\nb\nc\rd")).IsEquivalentTo(["a", "b", "c", "d"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Default_TreatsCrLfAsOneSeparator()
    {
        await Assert.That(Split("a\r\n\r\nb")).IsEquivalentTo(["a", "", "b"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task TrailingSeparator_DoesNotAddAnEmptyLine()
    {
        await Assert.That(Split("a\nb\n")).IsEquivalentTo(["a", "b"], CollectionOrdering.Matching);
        await Assert.That(Split("a\n\n")).IsEquivalentTo(["a", ""], CollectionOrdering.Matching);
    }

    [Test]
    public async Task EmptyContent_HasNoLines()
    {
        await Assert.That(Split("")).IsEmpty();
    }

    [Test]
    public async Task CustomSeparators_EarliestWins_ThenLongest()
    {
        await Assert.That(Split("a;b;;c", ";", ";;")).IsEquivalentTo(["a", "b", "c"], CollectionOrdering.Matching);
        await Assert.That(Split("a|b;c", ";", "|")).IsEquivalentTo(["a", "b", "c"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task CustomSeparators_DoNotSplitOnNewlines()
    {
        await Assert.That(Split("a\nb;c", ";")).IsEquivalentTo(["a\nb", "c"], CollectionOrdering.Matching);
    }
}
