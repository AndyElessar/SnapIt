namespace SnapIt.Generator.Tests;

/// <summary>The hook that registers <c>--snapit-accept</c> and <c>--snapit-track</c> with Microsoft.Testing.Platform (design.md §8).</summary>
public class TestingPlatformHookTests
{
    private const string Source = "public class MyTest { [TUnit.Core.Test] public Task Method() => Snap(\"x\"); }";

    [Test]
    public async Task WithTheTestingPlatform_TheHookIsEmitted_AndCompiles()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run(Source);

        await Assert.That(result.HookSource).IsNotNull();
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedCodeWarnings).IsEmpty();
        await Assert.That(result.Output.GetTypeByMetadataName("SnapIt.Generated.SnapItTestingPlatformBuilderHook")).IsNotNull();
    }

    [Test]
    public async Task TheHook_RegistersTheOptions_AndTurnsThemOn()
    {
        string hook = GeneratorHarness.Run(Source).HookSource!;

        await Assert.That(hook).Contains("private const string AcceptOptionName = \"snapit-accept\";");
        await Assert.That(hook).Contains("private const string TrackOptionName = \"snapit-track\";");
        await Assert.That(hook).Contains("builder.CommandLine.AddProvider(");
        await Assert.That(hook).Contains("global::SnapIt.Internal.SnapshotAcceptance.Enable();");
        await Assert.That(hook).Contains("global::SnapIt.Internal.SnapshotTracking.Enable();");

        // From the parsed options, so a response file (@file) works; not from the raw arguments
        await Assert.That(hook).Contains("if (commandLineOptions.IsOptionSet(AcceptOptionName))");
        await Assert.That(hook).Contains("if (commandLineOptions.IsOptionSet(TrackOptionName))");
        await Assert.That(hook).DoesNotContain("Array.IndexOf(args");
    }

    [Test]
    public async Task WithoutSnapCalls_TheHookIsStillEmitted()
    {
        // build/SnapIt.targets names the hook whether or not the project calls Snap
        GeneratorHarness.Result result = GeneratorHarness.Run("public class Empty { }");

        await Assert.That(result.GeneratedSource).IsNull();
        await Assert.That(result.HookSource).IsNotNull();
        await Assert.That(result.CompilationErrors).IsEmpty();
    }

    [Test]
    public async Task WithoutTheTestingPlatform_NoHookIsEmitted()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("public class Empty { }", testingPlatform: false);

        await Assert.That(result.HookSource).IsNull();
        await Assert.That(result.CompilationErrors).IsEmpty();
    }
}
