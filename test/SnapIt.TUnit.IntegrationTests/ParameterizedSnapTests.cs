namespace SnapIt.TUnit.IntegrationTests;

public class ParameterizedSnapTests
{
    [Test]
    [Arguments("value1")]
    [Arguments("value2")]
    public Task OneParameter(string p1) => Snap($"input: {p1}");

    [Test]
    [Arguments(1, null)]
    [Arguments(2.5, "a/b")]
    public Task MixedValues(double number, string? text) => Snap($"{number} {text}");

    [Test]
    [Arguments("x")]
    public Task WithCancellationToken(string p1, CancellationToken cancellationToken) => Snap($"input: {p1}");

    public static IEnumerable<(string, int)> Rows() => [("from method", 3)];

    [Test]
    [MethodDataSource(nameof(Rows))]
    public Task FromMethodDataSource(string text, int count) => Snap($"{text} x{count}");

    [Test]
    [MatrixDataSource]
    public Task FromMatrix([Matrix("a", "b")] string text, [Matrix(1)] int count) => Snap($"{text} x{count}");

    // A collection is joined with '+' in the file name (design.md §7.1)
    [Test]
    [Arguments(new[] { 1, 2, 3 })]
    public Task ArrayValue(int[] values) => Snap(string.Join(",", values));

    // A value is cut at 50 characters in the file name
    [Test]
    [Arguments("a value that is longer than the fifty characters that a file name keeps")]
    public Task LongValue(string text) => Snap(text);
}

/// <summary>A test in a base class uses the name of that class, so its subclasses share one snapshot file (design.md §7.1).</summary>
public abstract class SharedSnapTests
{
    [Test]
    public Task Shared() => Snap("the same for every subclass");
}

[InheritsTests]
public class FirstSharedSnapTests : SharedSnapTests;

[InheritsTests]
public class SecondSharedSnapTests : SharedSnapTests;
