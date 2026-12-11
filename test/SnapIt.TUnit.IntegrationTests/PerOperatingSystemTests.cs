namespace SnapIt.TUnit.IntegrationTests;

/// <summary>CI runs these on Windows, Linux and macOS, so each has its own expected files.</summary>
public class PerOperatingSystemTests
{
    private static string Current =>
        OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : "macOS";

    [Test]
    [SnapItOptions(PerOperatingSystem = true)]
    public Task ByAttribute() => Snap($"runs on {Current}");

    [Test]
    public Task ByCall_WithTheTargetFramework() =>
        Snap($"runs on {Current} and .NET {Environment.Version.Major}").PerOperatingSystem().PerTargetFramework();
}
