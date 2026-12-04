using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>Include in line mode: keeps only matching lines (design.md §6.2).</summary>
public class IncludeTests
{
    private const string Log = "INFO start\nERROR disk\nINFO retry\nERROR net\nINFO end";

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
    public async Task Include_KeepsOnlyMatchingLines()
    {
        string received = await Received(() => SnapFactory.Create(Log, Target).Split().Include(Line.StartsWith("ERROR")));

        await Assert.That(received).IsEqualTo("ERROR disk\nERROR net\n");
    }

    [Test]
    public async Task Include_RunsInCallOrderWithTheOtherSteps()
    {
        string received = await Received(() => SnapFactory.Create(Log, Target)
            .Split()
            .From(Line.Contains("retry"))            // Sees every line
            .Include(Line.StartsWith("ERROR"))
            .Replace("ERROR", "E")                   // Later steps only see the kept lines
            .Exclude(Line.Is("E disk")));            // Was dropped by From already

        await Assert.That(received).IsEqualTo("E net\n");
    }

    [Test]
    public async Task Include_AfterReplace_SeesTheReplacedLine()
    {
        string received = await Received(() => SnapFactory.Create(Log, Target)
            .Split()
            .Replace("INFO", "I")
            .Include(l => l.StartsWith("I ")));

        await Assert.That(received).IsEqualTo("I start\nI retry\nI end\n");
    }

    [Test]
    public async Task Include_WithoutAnyMatch_IsAnEmptySnapshot_NotAnError()
    {
        string received = await Received(() => SnapFactory.Create(Log, Target).Split().Include(Line.Contains("WARN")));

        await Assert.That(received).IsEqualTo("");
    }

    [Test]
    public async Task Include_OnAnAsynchronousSource()
    {
        string received = await Received(() =>
            SnapFactory.Create(new StringReader(Log), Target).Split().Include(Line.StartsWith("ERROR")).Exclude(Line.EndsWith("net")));

        await Assert.That(received).IsEqualTo("ERROR disk\n");
    }

    [Test]
    public async Task Include_NullPredicate_Throws()
    {
        await Assert.That(() => { _ = SnapFactory.Create(Log, Target).Split().Include(null!); }).Throws<ArgumentNullException>();
        await Assert.That(() => SnapFactory.Create(new StringReader(Log), Target).Split().Include(null!)).Throws<ArgumentNullException>();
    }
}
