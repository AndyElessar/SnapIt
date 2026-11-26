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

    [Test]
    public async Task AsyncSource()
    {
        using StringReader reader = new("read asynchronously");

        await Snap(reader).WithCancellation(TestContext.CurrentContext.CancellationToken);
    }
}
