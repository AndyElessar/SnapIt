using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>Line mode: Split, Exclude and line-based From/To (design.md §6.2).</summary>
public class LineModeTests
{
    private const string Code = """
        using System;
        using System.IO;
        namespace Demo;
        #region R1
        int a = 1;
        #endregion
        #region R2
        int b = 2;
        #endregion
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private WholeSnap Snap(string content) => SnapFactory.Create(content, Target);

    /// <summary>Runs the snapshot (it fails because there is no expected file) and returns the received content.</summary>
    private async Task<string> Received(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllText(Target.ReceivedPath);
    }

    [Test]
    public async Task Split_EndsEveryLineWithLf()
    {
        string received = await Received(() => Snap("a\r\nb\rc").Split());

        await Assert.That(received).IsEqualTo("a\nb\nc\n");
    }

    [Test]
    public async Task EmptyLastLine_IsCompared()
    {
        // Only one final newline is ignored (design.md §7.3): the empty line after "a" is content
        File.WriteAllText(Target.ExpectedPath, "a\n");
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => Snap("a\n\n").Split());
        await Assert.That(File.ReadAllText(Target.ReceivedPath)).IsEqualTo("a\n\n");

        File.WriteAllText(Target.ExpectedPath, "a\n\n");
        await Snap("a\n\n").Split();
    }

    [Test]
    public async Task EmptyLastLine_LeftByAFilter_IsCompared()
    {
        File.WriteAllText(Target.ExpectedPath, "a\n");

        await Assert.ThrowsAsync<SnapshotMismatchException>(() => Snap("a\n\ndebug").Split().Exclude(l => l.SequenceEqual("debug")));
        await Snap("a\ndebug").Split().Exclude(l => l.SequenceEqual("debug"));
    }

    [Test]
    public async Task Split_WithCustomSeparators()
    {
        string received = await Received(() => Snap("a;b,c").Split(";", ","));

        await Assert.That(received).IsEqualTo("a\nb\nc\n");
    }

    [Test]
    public async Task Exclude_RemovesMatchingLines()
    {
        string received = await Received(() => Snap(Code).Split().Exclude(l => l.StartsWith("using ")));

        await Assert.That(received).StartsWith("namespace Demo;\n#region R1");
    }

    [Test]
    public async Task FromAndTo_KeepTheFirstBlock_WithMarkerLines()
    {
        string received = await Received(() => Snap(Code).Split()
            .From(l => l.StartsWith("#region"))
            .To(l => l.StartsWith("#endregion")));

        await Assert.That(received).IsEqualTo("#region R1\nint a = 1;\n#endregion\n");
    }

    [Test]
    public async Task From_Only_KeepsToTheEnd()
    {
        string received = await Received(() => Snap(Code).Split().From(l => l.SequenceEqual("#region R2")));

        await Assert.That(received).IsEqualTo("#region R2\nint b = 2;\n#endregion\n");
    }

    [Test]
    public async Task To_Only_KeepsFromTheStart()
    {
        string received = await Received(() => Snap(Code).Split().To(l => l.StartsWith("namespace")));

        await Assert.That(received).IsEqualTo("using System;\nusing System.IO;\nnamespace Demo;\n");
    }

    [Test]
    public async Task Filters_RunInCallOrder()
    {
        // Exclude first: the "#region R1" line is gone, so From finds "#region R2"
        string excludeFirst = await Received(() => Snap(Code).Split()
            .Exclude(l => l.SequenceEqual("#region R1"))
            .From(l => l.StartsWith("#region"))
            .To(l => l.StartsWith("#endregion")));

        await Assert.That(excludeFirst).IsEqualTo("#region R2\nint b = 2;\n#endregion\n");
    }

    [Test]
    public async Task ExcludeAfterFromTo_FiltersInsideTheBlock()
    {
        string received = await Received(() => Snap(Code).Split()
            .From(l => l.StartsWith("#region"))
            .To(l => l.StartsWith("#endregion"))
            .Exclude(l => l.StartsWith("#")));

        await Assert.That(received).IsEqualTo("int a = 1;\n");
    }

    [Test]
    public async Task WholeModeFiltersBeforeSplit_AreApplied()
    {
        string received = await Received(() => Snap(Code)
            .From("#region R2")
            .Split()
            .Exclude(l => l.StartsWith("#")));

        await Assert.That(received).IsEqualTo("int b = 2;\n");
    }

    [Test]
    [Arguments("From")]
    [Arguments("To")]
    public async Task MissingMarker_FailsWithFilterException_AndRemovesReceivedFile(string kind)
    {
        Func<Task> snap = kind == "From"
            ? () => Snap(Code).Split().From(l => l.StartsWith("missing"))
            : () => Snap(Code).Split().To(l => l.StartsWith("missing"));

        SnapshotFilterException? ex = await Assert.ThrowsAsync<SnapshotFilterException>(snap);

        await Assert.That(ex!.Message).Contains($"{kind}: no line matched");
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task To_StopsReadingAfterTheMarker()
    {
        int calls = 0;

        await Received(() => Snap("a\nb\nc\nd").Split().Exclude(_ => { calls++; return false; }).To(l => l.SequenceEqual("b")));

        await Assert.That(calls).IsEqualTo(2);
    }

    [Test]
    public async Task ReusedBuilder_IsNotChangedByLaterCalls()
    {
        string received = await Received(() =>
        {
            LineSnap lines = Snap("a\nb").Split();
            _ = lines.Exclude(l => l.SequenceEqual("a"));
            return lines;
        });

        await Assert.That(received).IsEqualTo("a\nb\n");
    }

    [Test]
    public async Task MatchingContent_PassesAgainstExpected()
    {
        File.WriteAllText(Target.ExpectedPath, "#region R1\nint a = 1;\n#endregion\n");

        await Snap(Code).Split()
            .From(l => l.StartsWith("#region"))
            .To(l => l.StartsWith("#endregion"));

        await Assert.That(File.Exists(Target.ReceivedPath)).IsFalse();
    }

    [Test]
    public async Task Split_WithoutSeparators_Throws()
    {
        await Assert.That(() => { _ = Snap("x").Split([]); }).Throws<ArgumentException>();
        await Assert.That(() => { _ = Snap("x").Split("a", ""); }).Throws<ArgumentException>();
    }
}
