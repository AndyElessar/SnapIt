using System.Diagnostics;

namespace SnapIt.Tests;

/// <summary>
/// <c>build/SnapIt.targets</c> gives the generator every target framework of the project, for
/// snapit-track (design.md §8). Each test evaluates a small project with MSBuild and builds nothing.
/// </summary>
public class TargetsTests
{
    private const string TwoTargetFrameworks = "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>";

    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    /// <param name="properties">The properties of the project file.</param>
    /// <param name="inheritedProperties">The properties of a <c>Directory.Build.props</c> file; null for no such file.</param>
    [Test]
    [Arguments("<TargetFramework>net10.0</TargetFramework>", null, "")]
    [Arguments(TwoTargetFrameworks, null, "net10.0,net11.0")]
    // The run-time code removes the empty entries (SnapshotTracking.RegisterCallSites)
    [Arguments("<TargetFrameworks>\n  net10.0;\n  net11.0 ;\n</TargetFrameworks>", null, ",net10.0,net11.0,")]
    [Arguments(TwoTargetFrameworks + "<SnapItProjectTargetFrameworks>net11.0</SnapItProjectTargetFrameworks>", null, "net11.0")]
    [Arguments(TwoTargetFrameworks + "<SnapItProjectTargetFrameworks>\n  net11.0;\n  net10.0\n</SnapItProjectTargetFrameworks>", null, "net11.0,net10.0")]
    // The project has one target framework, but the list still has both: the project must set SnapItProjectTargetFrameworks
    [Arguments("<TargetFramework>net11.0</TargetFramework>", TwoTargetFrameworks, "net10.0,net11.0")]
    [Arguments("<TargetFramework>net11.0</TargetFramework><SnapItProjectTargetFrameworks>net11.0</SnapItProjectTargetFrameworks>", TwoTargetFrameworks, "net11.0")]
    public async Task TheTargetFrameworkList_HasCommas(string properties, string? inheritedProperties, string expected)
    {
        string project = Path.Combine(_dir, "Tests.csproj");
        File.WriteAllText(project,
            $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>{properties}</PropertyGroup>
              <Import Project="{Path.Combine(AppContext.BaseDirectory, "SnapIt.targets")}" />
            </Project>
            """);

        // Always written, so that MSBuild does not find such files above the temporary directory
        File.WriteAllText(
            Path.Combine(_dir, "Directory.Build.props"),
            $"<Project><PropertyGroup>{inheritedProperties}</PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(_dir, "Directory.Build.targets"), "<Project />");
        File.WriteAllText(Path.Combine(_dir, "Directory.Packages.props"), "<Project />");

        await Assert.That(await EvaluateAsync(project, "_SnapItTargetFrameworkList")).IsEqualTo(expected);
    }

    private async Task<string> EvaluateAsync(string project, string property)
    {
        ProcessStartInfo startInfo = new("dotnet", ["msbuild", project, "-nologo", $"-getProperty:{property}"])
        {
            WorkingDirectory = _dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(startInfo)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("dotnet msbuild did not end in 2 minutes.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"dotnet msbuild failed with exit code {process.ExitCode}: {await output}{await error}");
        }

        return (await output).Trim();
    }
}
