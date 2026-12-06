using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>Snapshots of different tests that end up with the same file, and parallel runs (design.md §8).</summary>
public class NameCollisionTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget For(object? value) => SnapshotTarget.ForTest(_dir, "MyTest.Method", ["value"], [value]);

    /// <summary>Runs a snapshot; the first run fails only because no expected file exists.</summary>
    private static async Task Run(SnapshotTarget target) =>
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("content", target));

    [Test]
    [Arguments("a b", "a/b")]
    [Arguments("Value", "value")]
    public async Task DifferentValues_WithTheSameFileName_Fail(string first, string second)
    {
        await Run(For(first));

        SnapshotConfigurationException? error = await Assert.ThrowsAsync<SnapshotConfigurationException>(
            () => SnapFactory.Create("content", For(second)));

        await Assert.That(error!.Message).Contains($"'MyTest.Method@value={first}' and 'MyTest.Method@value={second}'");
    }

    [Test]
    public async Task ValuesCutAt50Chars_Fail()
    {
        string prefix = new('x', 50);
        await Run(For(prefix + "1"));

        await Assert.ThrowsAsync<SnapshotConfigurationException>(() => SnapFactory.Create("content", For(prefix + "2")));
    }

    [Test]
    public async Task SameValueAgain_IsARetry_NotACollision()
    {
        await Run(For("a b"));
        await Run(For("a b"));
    }

    [Test]
    public async Task WithCaseName_GivesEachSnapshotItsOwnFile()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("content", For("a b")).WithCaseName("space"));
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("content", For("a/b")).WithCaseName("slash"));
    }

    [Test]
    public async Task SameCaseName_ForDifferentValues_Fails()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("content", For("a")).WithCaseName("x"));

        SnapshotConfigurationException? error = await Assert.ThrowsAsync<SnapshotConfigurationException>(
            () => SnapFactory.Create("content", For("b")).WithCaseName("x"));

        await Assert.That(error!.Message).Contains("'MyTest.Method@x (@value=a)' and 'MyTest.Method@x (@value=b)'");
    }

    [Test]
    public async Task SameCaseName_ForTheSameValue_IsARetry_NotACollision()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("content", For("a")).WithCaseName("x"));
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("content", For("a")).WithCaseName("x"));
    }

    [Test]
    public async Task CaseNameCalledTwice_OnlyTheLastCounts()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("content", For("a")).WithCaseName("x"));
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("content", For("a")).WithCaseName("y").WithCaseName("x"));
    }

    [Test]
    public async Task ParallelRunsOfOneSnapshot_DoNotBlockEachOther()
    {
        SnapshotTarget target = new(_dir, "MyTest.Parallel");
        File.WriteAllText(target.ExpectedPath, "same content");

        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(async () => await SnapFactory.Create("same content", target))));

        await Assert.That(Directory.GetFiles(_dir)).IsEquivalentTo([target.ExpectedPath], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ParallelMismatches_LeaveOneReceivedFile_AndNothingElseInTheSnapshotDirectory()
    {
        SnapshotTarget target = new(_dir, "MyTest.Parallel");
        File.WriteAllText(target.ExpectedPath, "old");

        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(async () =>
            await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("new", target)))));

        await Assert.That(Directory.GetFiles(_dir)).IsEquivalentTo([target.ExpectedPath, target.ReceivedPath]);
        await Assert.That(File.ReadAllText(target.ReceivedPath)).IsEqualTo("new");
    }

    [Test]
    public async Task Match_RemovesReceivedFileFromAnEarlierRun()
    {
        SnapshotTarget target = new(_dir, "MyTest.Method");
        File.WriteAllText(target.ExpectedPath, "content");
        File.WriteAllText(target.ReceivedPath, "stale");

        await SnapFactory.Create("content", target);

        await Assert.That(Directory.GetFiles(_dir)).IsEquivalentTo([target.ExpectedPath], CollectionOrdering.Matching);
    }
}
