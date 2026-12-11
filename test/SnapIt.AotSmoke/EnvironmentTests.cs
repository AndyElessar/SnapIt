namespace SnapIt.AotSmoke;

/// <summary>
/// Separate files for each environment (design.md §7.4), run under NativeAOT. CI publishes for
/// win-x64, linux-x64 and osx-arm64, so each of them has its expected files.
/// </summary>
public class EnvironmentTests
{
    [Test]
    [SnapItOptions(PerTargetFramework = true)]
    public Task TargetFrameworkAndOperatingSystem() => Snap("one file for each target framework and operating system").PerOperatingSystem();

    [Test]
    public Task Architecture() => Snap("one file for each architecture").PerArchitecture();
}
