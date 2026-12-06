using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>A run with --snapit-accept or SNAPIT_ACCEPT writes the expected file instead of failing (design.md §8).</summary>
public class AcceptanceTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private SnapshotTarget BinaryTarget => Target with { Format = SnapshotFormat.Binary };

    /// <summary>Turns the switch on for this test only; the state follows the async flow.</summary>
    private static void Accept(bool onCi = false) => SnapshotAcceptance.Override((Requested: true, OnCi: onCi));

    /// <summary>Every way the content reaches the comparison: in memory, streamed, and line mode.</summary>
    public static IEnumerable<Func<(string Name, Func<string, SnapshotTarget, Task> Snap)>> TextPaths()
    {
        yield return () => ("in memory", (content, target) => SnapFactory.Create(content, target));
        yield return () => ("streamed", (content, target) => SnapFactory.Create(new StringReader(content), target));
        yield return () => ("line mode", (content, target) => SnapFactory.Create(content, target).Split());
    }

    [Test]
    [MethodDataSource(nameof(TextPaths))]
    public async Task NoExpectedFile_WritesIt_AndPasses(string name, Func<string, SnapshotTarget, Task> snap)
    {
        Accept();

        await snap("a\r\nb", Target);

        await Assert.That(File.ReadAllText(Target.ExpectedPath).TrimEnd('\n')).IsEqualTo("a\nb");
        await Assert.That(File.Exists(Target.ReceivedPath)).IsFalse();
    }

    [Test]
    [MethodDataSource(nameof(TextPaths))]
    public async Task Mismatch_ReplacesTheExpectedFile_DeletesTheReceivedFile_AndPasses(
        string name, Func<string, SnapshotTarget, Task> snap)
    {
        File.WriteAllText(Target.ExpectedPath, "old\nlonger than the new content");
        File.WriteAllText(Target.ReceivedPath, "left by an earlier run");
        Accept();

        await snap("new", Target);

        await Assert.That(File.ReadAllText(Target.ExpectedPath).TrimEnd('\n')).IsEqualTo("new");
        await Assert.That(File.Exists(Target.ReceivedPath)).IsFalse();
    }

    [Test]
    public async Task Accepted_ThenTheSameContentMatches_WithoutTheSwitch()
    {
        Accept();
        await (Task)SnapFactory.Create("content", Target);

        SnapshotAcceptance.Override((Requested: false, OnCi: false));
        await (Task)SnapFactory.Create("content", Target);
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("other", Target));
    }

    [Test]
    public async Task Match_LeavesTheExpectedFileAlone()
    {
        File.WriteAllText(Target.ExpectedPath, "a\r\nb\r\n");   // Equal after normalization
        Accept();

        await (Task)SnapFactory.Create("a\nb", Target);

        await Assert.That(File.ReadAllText(Target.ExpectedPath)).IsEqualTo("a\r\nb\r\n");
    }

    [Test]
    public async Task Binary_InMemoryAndStream_AreAccepted()
    {
        File.WriteAllBytes(BinaryTarget.ExpectedPath, [9, 9, 9, 9]);
        Accept();

        await (Task)SnapFactory.CreateBinary([1, 2, 3], BinaryTarget);
        await Assert.That(File.ReadAllBytes(BinaryTarget.ExpectedPath)).IsEquivalentTo(new byte[] { 1, 2, 3 }, CollectionOrdering.Matching);

        await (Task)SnapFactory.CreateBinary(new MemoryStream([4, 5]), BinaryTarget);
        await Assert.That(File.ReadAllBytes(BinaryTarget.ExpectedPath)).IsEquivalentTo(new byte[] { 4, 5 }, CollectionOrdering.Matching);
        await Assert.That(File.Exists(BinaryTarget.ReceivedPath)).IsFalse();
    }

    [Test]
    public async Task FilterError_StillFails()
    {
        Accept();

        await Assert.ThrowsAsync<SnapshotFilterException>(() => SnapFactory.Create("content", Target).From("missing"));

        await Assert.That(File.Exists(Target.ExpectedPath)).IsFalse();
    }

    [Test]
    public async Task OnCi_TheSwitchIsIgnored_AndTheMessageSaysSo()
    {
        Accept(onCi: true);

        SnapshotMismatchException? error = await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.Create("content", Target));

        await Assert.That(File.Exists(Target.ExpectedPath)).IsFalse();
        await Assert.That(File.ReadAllText(Target.ReceivedPath)).IsEqualTo("content");
        await Assert.That(error!.Message).EndsWith(
            "--snapit-accept and SNAPIT_ACCEPT are ignored on a CI server (CI or TF_BUILD is set).");
    }

    [Test]
    [Arguments("1", true)]
    [Arguments("true", true)]
    [Arguments("TRUE", true)]
    [Arguments("True", true)]
    [Arguments("0", false)]
    [Arguments("false", false)]
    [Arguments("yes", false)]
    [Arguments(" 1", false)]
    [Arguments("", false)]
    [Arguments(null, false)]
    public async Task EnvironmentVariable_IsOn_For1AndTrueOnly(string? value, bool expected)
    {
        // SNAPIT_ACCEPT, CI and TF_BUILD are read once for the process, so only their values are tested here
        await Assert.That(SnapshotAcceptance.IsTrueValue(value)).IsEqualTo(expected);
    }

    [Test]
    public async Task WithoutTheSwitch_TheMessageDoesNotMentionCi()
    {
        SnapshotAcceptance.Override((Requested: false, OnCi: true));

        SnapshotMismatchException? error = await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.Create("content", Target));

        await Assert.That(error!.Message).DoesNotContain("CI server");
    }
}
