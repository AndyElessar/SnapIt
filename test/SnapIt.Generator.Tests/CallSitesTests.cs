namespace SnapIt.Generator.Tests;

/// <summary>The call sites that generated code gives to the core for <c>--snapit-track</c> (design.md §8).</summary>
public class CallSitesTests
{
    [Test]
    public async Task ACall_IsRegistered_WithItsDirectoryAndTheStartOfItsName()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run(
            "public class MyTest { [TUnit.Core.Test] public Task Method() => Snap(\"x\"); }");

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedCodeWarnings).IsEmpty();
        await Assert.That(result.CallSitesSource).IsNotNull();
        await Assert.That(result.CallSitesSource!).Contains("[global::System.Runtime.CompilerServices.ModuleInitializer]");
        await Assert.That(result.CallSitesSource!).Contains("""SnapshotTracking.RegisterCallSites("C:\\repo\\", "", "", static () => new (string, string)[]""");
        await Assert.That(result.CallSitesSource!).Contains("""("C:\\repo\\tests", "MyTest.Method"),""");
    }

    [Test]
    public async Task TheTargetFrameworksOfTheProject_AreRegistered()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run(
            "public class MyTest { [TUnit.Core.Test] public Task Method() => Snap(\"x\"); }",
            targetFramework: "net10.0",
            targetFrameworks: "net10.0,net11.0");

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.CallSitesSource!).Contains("""RegisterCallSites("C:\\repo\\", "net10.0", "net10.0,net11.0", static () =>""");
    }

    [Test]
    public async Task AParameterizedTest_StopsBeforeTheArgumentValues()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                [TUnit.Core.Arguments("a")]
                public Task Method(string p1) => Snap(p1);
            }
            """);

        await Assert.That(result.CallSitesSource!).Contains("\", \"MyTest.Method\"),");
        await Assert.That(result.CallSitesSource!).DoesNotContain("p1");
    }

    [Test]
    public async Task ConstantCaseNames_AreEachACallSite_AndOtherCaseNamesUseTheMethod()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public async Task Method()
                {
                    await Snap("x").WithCaseName("before");
                    await Snap("y").WithCaseName("after");
                }

                [TUnit.Core.Test]
                public async Task Other()
                {
                    await Snap("x").WithCaseName(Environment.MachineName);
                    await Snap("y").WithCaseName(Environment.UserName);
                }
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.CallSitesSource!).Contains("\"MyTest.Method@before\"");
        await Assert.That(result.CallSitesSource!).Contains("\"MyTest.Method@after\"");

        // The two calls of Other give one entry
        await Assert.That(result.CallSitesSource!.Split("\"MyTest.Other\"").Length).IsEqualTo(2);
    }

    [Test]
    public async Task AConstantWithName_IsTheStart_AlsoWhenTheRestIsOnlyKnownAtRunTime()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                [TUnit.Core.Arguments("a")]
                public Task Method(string p1) => Snap(p1).WithName("Custom");
            }

            public static class Helper
            {
                public static Task Dynamic(string value, string test) => Snap(value).WithName("Report").WithCaseName(test);
                public static Task Constant(string value) => Snap(value).WithName("Fixed").WithCaseName("a");
                public static Task PerOs(string value, bool enabled) => Snap(value).WithName("Layout").PerOperatingSystem(enabled);
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.CallSitesSource!).Contains("\"Custom\"),");
        await Assert.That(result.CallSitesSource!).Contains("\"Report\"),");
        await Assert.That(result.CallSitesSource!).Contains("\"Fixed@a\"),");
        await Assert.That(result.CallSitesSource!).Contains("\"Layout\"),");
    }

    [Test]
    public async Task AWithNameThatIsNotAConstant_HasNoCallSite()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public static class Helper
            {
                public static Task Verify(string value, string test) => Snap(value).WithName("Orders." + test);
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource).IsNotNull();
        await Assert.That(result.CallSitesSource).IsNull();
    }

    [Test]
    public async Task ADirectoryOption_IsResolvedTheSameWayAsForTheSnapshot()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            [SnapIt.SnapItOptions(Directory = "Snapshots")]
            public class MyTest { [TUnit.Core.Test] public Task Method() => Snap("x"); }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.CallSitesSource!).Contains(
            """(global::SnapIt.Internal.SnapshotDirectory.Resolve("C:\\repo\\tests", "C:\\repo\\", null, "Snapshots"), "MyTest.Method"),""");
    }

    [Test]
    public async Task WithoutCalls_NothingIsEmitted()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("public class Empty { }");

        await Assert.That(result.CallSitesSource).IsNull();
    }
}
