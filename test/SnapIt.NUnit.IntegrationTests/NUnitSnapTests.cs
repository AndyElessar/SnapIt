namespace SnapIt.NUnit.IntegrationTests;

/// <summary>SnapIt with the real NUnit package: test recognition and TestCase arguments in file names.</summary>
public class NUnitSnapTests
{
    [Test]
    public Task Basic() => Snap("hello from NUnit");

    [TestCase("first", 1)]
    [TestCase("second", 2)]
    public Task Parameterized(string name, int count) => Snap($"{name} x{count}");

    private static readonly object[] Sources = [new object[] { "from source" }];

    [TestCaseSource(nameof(Sources))]
    public Task FromSource(string text) => Snap(text);

    // NUnit gives both values of a bool to a theory
    [Theory]
    public Task TheoryWithBool(bool flag) => Snap($"flag: {flag}");

    [Test]
    public Task FromValues([Values("a", "b")] string text, [Values(1)] int count) => Snap($"{text} x{count}");

    [Test]
    public async Task AsyncSource()
    {
        using StringReader reader = new("read asynchronously");

        await Snap(reader).WithCancellation(TestContext.CurrentContext.CancellationToken);
    }
}
