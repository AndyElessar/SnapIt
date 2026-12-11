namespace SnapIt.PackageSmoke;

public class PackageTests
{
    [Test]
    public Task Basic() => Snap("hello from the package");

    [Test]
    [Arguments("a", 1)]
    public Task Parameterized(string text, int count) => Snap($"{text} {count}");

    // The generator gets the target framework through the build files of the package (design.md §7.4)
    [Test]
    [SnapItOptions(PerTargetFramework = true)]
    public Task PerTargetFramework() => Snap("one file for each target framework");
}
