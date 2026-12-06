namespace SnapIt.XUnit.IntegrationTests;

/// <summary>SnapIt with the real xUnit v3 package: test recognition and InlineData arguments in file names.</summary>
public class XUnitSnapTests
{
    [Fact]
    public Task Basic() => Snap("hello from xUnit");

    [Theory]
    [InlineData("first", 1)]
    [InlineData("second", 2)]
    public Task Parameterized(string name, int count) => Snap($"{name} x{count}");

    public static TheoryData<string> Sources => ["from member data"];

    [Theory]
    [MemberData(nameof(Sources))]
    public Task FromMemberData(string text) => Snap(text);

    public class Rows : TheoryData<string, int>
    {
        public Rows() => Add("from class data", 3);
    }

    [Theory]
    [ClassData(typeof(Rows))]
    public Task FromClassData(string text, int count) => Snap($"{text} x{count}");

    [Fact]
    public async Task AsyncSource()
    {
        using StringReader reader = new("read asynchronously");

        await Snap(reader).WithCancellation(TestContext.Current.CancellationToken);
    }
}
