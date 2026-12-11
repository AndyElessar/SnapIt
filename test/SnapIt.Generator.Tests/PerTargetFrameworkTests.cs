using Microsoft.CodeAnalysis;

namespace SnapIt.Generator.Tests;

/// <summary>The option PerTargetFramework (design.md §7.4) and SNAP013.</summary>
public class PerTargetFrameworkTests
{
    private const string Initializer = """{ TargetFramework = "net10.0" }""";

    [Test]
    public async Task WithoutTheOption_TheTargetFrameworkIsNotEmitted()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap("x");
            }
            """, targetFramework: "net10.0");

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).DoesNotContain("TargetFramework");
    }

    [Test]
    public async Task GlobalOption_AppliesToEveryCall()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            [assembly: SnapIt.SnapItGlobalOptions(PerTargetFramework = true)]

            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap("x");

                [TUnit.Core.Test]
                [TUnit.Core.Arguments("a")]
                public Task WithArgs(string p1) => Snap(p1);
            }
            """, targetFramework: "net10.0");

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("\"MyTest.Method\") " + Initializer);
        await Assert.That(result.GeneratedSource!).Contains(") with " + Initializer);
    }

    [Test]
    public async Task InnermostLevelThatSetsTheOption_Decides()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            [assembly: SnapIt.SnapItGlobalOptions(PerTargetFramework = true)]

            [SnapIt.SnapItOptions(PerTargetFramework = false)]
            public class Outer
            {
                [TUnit.Core.Test]
                public Task OffByClass() => Snap("x");

                [TUnit.Core.Test]
                [SnapIt.SnapItOptions(PerTargetFramework = true)]
                public Task OnByMethod() => Snap("x");

                // Sets only the directory, so the class still decides
                [TUnit.Core.Test]
                [SnapIt.SnapItOptions(Directory = "Sub")]
                public Task DirectoryOnly() => Snap("x");
            }
            """, targetFramework: "net10.0");

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("\"Outer.OffByClass\"));");
        await Assert.That(result.GeneratedSource!).Contains("\"Outer.OnByMethod\") " + Initializer);
        await Assert.That(result.GeneratedSource!).Contains("\"Outer.DirectoryOnly\", Root: \"C:\\\\repo\\\\tests\"));");
    }

    [Test]
    public async Task UnknownTargetFramework_ReportsSnap013_OnlyForCallsWithTheOption()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                [SnapIt.SnapItOptions(PerTargetFramework = true)]
                public Task Separate() => Snap("x");

                [TUnit.Core.Test]
                public Task Shared() => Snap("x");
            }
            """);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single(d => d.Id == "SNAP013");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        await Assert.That(diagnostic.Location.GetLineSpan().StartLinePosition.Line).IsEqualTo(4);
    }

    [Test]
    public async Task SameName_WithAndWithoutTheOption_IsNotACollision()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                [SnapIt.SnapItOptions(PerTargetFramework = true)]
                public Task First() => Snap("x").WithName("Same");

                [TUnit.Core.Test]
                public Task Second() => Snap("x").WithName("Same");

                [TUnit.Core.Test]
                [SnapIt.SnapItOptions(PerTargetFramework = true)]
                public Task Third() => Snap("x").WithName("Same");
            }
            """, targetFramework: "net10.0");

        // First and Third use Same.net10.0; Second uses Same
        Diagnostic diagnostic = result.GeneratorDiagnostics.Single(d => d.Id == "SNAP007");
        await Assert.That(diagnostic.Location.GetLineSpan().StartLinePosition.Line).IsEqualTo(11);
    }
}
