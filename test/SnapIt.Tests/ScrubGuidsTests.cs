using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>ScrubGuids and Replacement.Guids: numbered placeholders (design.md §6.3).</summary>
public class ScrubGuidsTests
{
    private const string A = "3f2a8c1e-0000-4000-8000-00000000000a";
    private const string B = "11111111-2222-3333-4444-555555555555";

    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private async Task<string> Received(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllText(Target.ReceivedPath);
    }

    [Test]
    public async Task Guids_AreNumberedInOrderOfFirstAppearance_AndTheSameGuidKeepsItsNumber()
    {
        string received = await Received(() =>
            SnapFactory.Create($"x {A} y {B} z {A.ToUpperInvariant()}", Target).ScrubGuids());

        await Assert.That(received).IsEqualTo("x Guid_1 y Guid_2 z Guid_1");
    }

    [Test]
    [Arguments($"{{{A}}}", "{Guid_1}")]                               // Braces stay
    [Arguments($"id_{A}/\"{A}\"", "id_Guid_1/\"Guid_1\"")]            // Next to punctuation
    [Arguments("3f2a8c1e000040008000000000000001", null)]              // No hyphens: could be a hash
    [Arguments($"f{A}", null)]                                         // Part of a longer run of letters and digits
    [Arguments($"{A}0", null)]
    [Arguments("3f2a8c1e-0000-4000-8000", null)]                       // Incomplete
    public async Task OnlyHyphenatedGuids_AreReplaced(string content, string? expected)
    {
        string received = await Received(() => SnapFactory.Create(content, Target).ScrubGuids());

        await Assert.That(received).IsEqualTo(expected ?? content);
    }

    [Test]
    public async Task EveryMode_GivesTheSameResult_AndLinesShareTheNumbers()
    {
        string content = $"x {A}\r\ny {B}\r\nz {A}";

        string whole = await Received(() => SnapFactory.Create(content, Target).ScrubGuids());
        string lines = await Received(() => SnapFactory.Create(content, Target).Split().ScrubGuids());
        string asyncWhole = await Received(() => SnapFactory.Create(new StringReader(content), Target).ScrubGuids());
        string asyncLines = await Received(() => SnapFactory.Create(new StringReader(content), Target).Split().ScrubGuids());
        string replacement = await Received(() => SnapFactory.Create(content, Target).Replace(Replacement.Guids));
        string replacementLines = await Received(() => SnapFactory.Create(content, Target).Split().Replace(Replacement.Guids));

        await Assert.That(whole).IsEqualTo("x Guid_1\ny Guid_2\nz Guid_1");
        // Line mode ends every line with \n, also the last one (design.md §6.2)
        await Assert.That(lines).IsEqualTo(whole + "\n");
        await Assert.That(asyncWhole).IsEqualTo(whole);
        await Assert.That(asyncLines).IsEqualTo(whole + "\n");
        await Assert.That(replacement).IsEqualTo(whole);
        await Assert.That(replacementLines).IsEqualTo(whole + "\n");
    }

    [Test]
    public async Task LaterSteps_SeeThePlaceholders()
    {
        string received = await Received(() => SnapFactory.Create($"a {A}\nb {B}", Target)
            .Split()
            .ScrubGuids()
            .Exclude(Line.EndsWith("Guid_1")));

        await Assert.That(received).IsEqualTo("b Guid_2\n");
    }

    [Test]
    public async Task Numbering_StartsAgainForEachRun_AlsoForTheSharedReplacement()
    {
        // If the numbers were kept, the second snapshot of each pair would get Guid_2
        string wholeFirst = await Received(() => SnapFactory.Create(A, Target).Replace(Replacement.Guids));
        string wholeSecond = await Received(() => SnapFactory.Create(B, Target).Replace(Replacement.Guids));
        string linesFirst = await Received(() => SnapFactory.Create(A, Target).Split().Replace(Replacement.Guids));
        string linesSecond = await Received(() => SnapFactory.Create(B, Target).Split().Replace(Replacement.Guids));

        await Assert.That([wholeFirst, wholeSecond, linesFirst, linesSecond]).IsEquivalentTo(["Guid_1", "Guid_1", "Guid_1\n", "Guid_1\n"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Numbering_IsNotAffectedByTheCulture()
    {
        // ar-SA can format digits with other characters
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("ar-SA");

        string received = await Received(() => SnapFactory.Create(A, Target).ScrubGuids());

        await Assert.That(received).IsEqualTo("Guid_1");
    }
}
