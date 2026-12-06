[assembly: Parallelize]

namespace SnapIt.MSTest.IntegrationTests;

/// <summary>SnapIt with the real MSTest package: test recognition and DataRow arguments in file names.</summary>
[TestClass]
public class MSTestSnapTests
{
    [TestMethod]
    public Task Basic() => Snap("hello from MSTest");

    [TestMethod]
    [DataRow("first", 1)]
    [DataRow("second", 2)]
    public Task Parameterized(string name, int count) => Snap($"{name} x{count}");

    // Obsolete in MSTest 4 but still in use; it derives from TestMethodAttribute, so it is recognized too
#pragma warning disable MSTEST0044
    [DataTestMethod]
#pragma warning restore MSTEST0044
    [DataRow(true)]
    public Task DataTestMethod(bool flag) => Snap($"flag: {flag}");

    public static IEnumerable<object[]> Rows => [["from dynamic data", 3]];

    [TestMethod]
    [DynamicData(nameof(Rows))]
    public Task FromDynamicData(string text, int count) => Snap($"{text} x{count}");

    [TestMethod]
    public async Task AsyncSource()
    {
        using StringReader reader = new("read asynchronously");

        await Snap(reader).WithCancellation(TestContext.CancellationToken);
    }

    public TestContext TestContext { get; set; } = null!;
}
