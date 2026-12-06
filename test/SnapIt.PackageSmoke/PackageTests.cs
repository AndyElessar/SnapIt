namespace SnapIt.PackageSmoke;

public class PackageTests
{
    [Test]
    public Task Basic() => Snap("hello from the package");

    [Test]
    [Arguments("a", 1)]
    public Task Parameterized(string text, int count) => Snap($"{text} {count}");
}
