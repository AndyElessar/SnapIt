using System.Text.RegularExpressions;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>The ready-made line predicates of <see cref="Line"/> (design.md §6.2).</summary>
public partial class LineTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    [GeneratedRegex(@"^\d+$")]
    private static partial Regex Number { get; }

    [Test]
    [Arguments("a #region b", true)]
    [Arguments("#region", true)]
    [Arguments("#Region", false)]    // Ordinal
    [Arguments("region", false)]
    public async Task Contains(string line, bool expected) =>
        await Assert.That(Line.Contains("#region")(line)).IsEqualTo(expected);

    [Test]
    [Arguments("using System;", true)]
    [Arguments("Using System;", false)]
    [Arguments(" using System;", false)]
    [Arguments("usin", false)]
    public async Task StartsWith(string line, bool expected) =>
        await Assert.That(Line.StartsWith("using ")(line)).IsEqualTo(expected);

    [Test]
    [Arguments("int a = 1;", true)]
    [Arguments(";", true)]
    [Arguments("int a = 1; ", false)]
    public async Task EndsWith(string line, bool expected) =>
        await Assert.That(Line.EndsWith(";")(line)).IsEqualTo(expected);

    [Test]
    [Arguments("---", true)]
    [Arguments("--- ", false)]
    [Arguments("", false)]
    public async Task Is(string line, bool expected) =>
        await Assert.That(Line.Is("---")(line)).IsEqualTo(expected);

    [Test]
    public async Task Is_WithAnEmptyValue_MatchesAnEmptyLine()
    {
        await Assert.That(Line.Is("")("")).IsTrue();
        await Assert.That(Line.Is("")(" ")).IsFalse();
    }

    [Test]
    [Arguments("123", true)]
    [Arguments("12a", false)]
    public async Task Matches(string line, bool expected) =>
        await Assert.That(Line.Matches(Number)(line)).IsEqualTo(expected);

    [Test]
    [Arguments("", true)]
    [Arguments(" \t", true)]
    [Arguments(" x ", false)]
    public async Task IsBlank(string line, bool expected) =>
        await Assert.That(Line.IsBlank(line)).IsEqualTo(expected);

    [Test]
    public async Task InvalidArguments_Throw()
    {
        await Assert.That(() => Line.Contains("")).Throws<ArgumentException>();
        await Assert.That(() => Line.Contains(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Line.StartsWith("")).Throws<ArgumentException>();
        await Assert.That(() => Line.EndsWith("")).Throws<ArgumentException>();
        await Assert.That(() => Line.Is(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Line.Matches(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task Predicates_WorkWithEveryLineFilter()
    {
        const string content = "using System;\n\n#region R1\nint a = 1;\n   \n#endregion\nint b = 2;";

        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create(content, Target)
            .Split()
            .Exclude(Line.StartsWith("using "))
            .Exclude(Line.IsBlank)
            .From(Line.Contains("#region"))
            .To(Line.Is("#endregion")));

        await Assert.That(File.ReadAllText(Target.ReceivedPath)).IsEqualTo("#region R1\nint a = 1;\n#endregion\n");
    }
}
