namespace SnapIt.TUnit.IntegrationTests;

/// <summary>
/// This project has two target frameworks, and <c>dotnet test</c> runs them at the same time. The
/// other test classes share one snapshot file for both; these snapshots have one file for each.
/// </summary>
[SnapItOptions(PerTargetFramework = true)]
public class PerTargetFrameworkTests
{
    [Test]
    public Task ContentDependsOnTheRuntime() => Snap($".NET {Environment.Version.Major}");

    [Test]
    [Arguments(2.5)]
    public Task Parameterized(double number) => Snap($"{number} on .NET {Environment.Version.Major}");

    [Test]
    [SnapItOptions(PerTargetFramework = false)]
    public Task MethodTurnsTheOptionOff() => Snap("the same on every runtime");

    [Test]
    public Task CallTurnsTheOptionOff() => Snap("the same on every runtime").PerTargetFramework(false);
}
