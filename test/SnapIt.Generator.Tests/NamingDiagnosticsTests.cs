using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace SnapIt.Generator.Tests;

/// <summary>SNAP001, SNAP003 (generator) and SNAP005 (analyzer).</summary>
public class NamingDiagnosticsTests
{
    [Test]
    public async Task NonTestMethod_WithoutFileName_ReportsSnap001()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class Helper
            {
                public Task NotATest() => Snap("x");
            }
            """);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("SNAP001");
        await Assert.That(diagnostic.GetMessage()).Contains("WithName");
        await Assert.That(diagnostic.Location.GetLineSpan().StartLinePosition.Line).IsEqualTo(2);
        await Assert.That(result.GeneratedSource).IsNull();
    }

    [Test]
    public async Task NonTestMethod_WithName_IsIntercepted()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public static class Helper
            {
                public static Task Check(string value) => Snap(value).WithName("Shared");
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("\"Helper.Check\"");
        // A helper has no test arguments, even though it has parameters
        await Assert.That(result.GeneratedSource!).DoesNotContain("ForTest");
    }

    [Test]
    public async Task TwoUnnamedCallsInOneTest_ReportSnap003OnTheSecond()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public async Task Method()
                {
                    await Snap("a");
                    await Snap("b");
                }
            }
            """);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("SNAP003");
        await Assert.That(diagnostic.GetMessage()).Contains("'Method'");
        await Assert.That(diagnostic.GetMessage()).Contains("for example WithCaseName(\"...\")");
        await Assert.That(diagnostic.Location.GetLineSpan().StartLinePosition.Line).IsEqualTo(6);
    }

    [Test]
    public async Task CallsInLambdasOfOneTest_CountTogether()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public async Task Method()
                {
                    Func<Task> a = () => Snap("a");
                    await a();
                    await Snap("b");
                }
            }
            """);

        await Assert.That(result.GeneratorDiagnostics.Select(d => d.Id)).IsEquivalentTo(["SNAP003"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(".WithName(\"Second\")")]
    [Arguments(".WithCaseName(\"Second\")")]
    public async Task NamedSecondCall_DoesNotReportSnap003(string naming)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public class MyTest
            {
                [TUnit.Core.Test]
                public async Task Method()
                {
                    await Snap("a");
                    await Snap("b"){{naming}};
                }
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
    }

    [Test]
    public async Task ReplaceInTheChain_IsInterceptedAndDoesNotNameTheCall()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public async Task Method()
                {
                    await Snap("a 1").Replace(new System.Text.RegularExpressions.Regex(@"\d+"), "#");
                    await Snap(new System.IO.StringReader("b")).Split().Replace("b", "c");
                    Snap("c").Replace("c", "d");
                }
            }
            """);

        // Replace is not a name: the second and third calls collide with the first, and the third is discarded.
        // The order of the two rules is not part of the behavior.
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics.Select(d => d.Id)).IsEquivalentTo(["SNAP003", "SNAP003", "SNAP009"], CollectionOrdering.Any);
        await Assert.That(result.GeneratedSource!).Contains("Snap0(string arg0)");
    }

    [Test]
    public async Task ScrubbersAndLinePredicatesInTheChain_CompileAndDoNotNameTheCall()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            using SnapIt;

            public class MyTest
            {
                static readonly Replacement[] Scrub = [Replacement.Guids, new("a", "b"), new(new System.Text.RegularExpressions.Regex("x"), m => "y")];

                [TUnit.Core.Test]
                public async Task Method()
                {
                    await Snap("a").ScrubGuids().Replace(Scrub);
                    await Snap(new System.IO.StringReader("b")).Split().Exclude(Line.IsBlank).From(Line.Contains("b")).ScrubGuids().Replace(Scrub);
                }
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics.Select(d => d.Id)).IsEquivalentTo(["SNAP003"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task UnnamedCallsInDifferentTests_DoNotReportSnap003()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task First() => Snap("a");

                [TUnit.Core.Test]
                public Task Second() => Snap("b");
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
    }

    [Test]
    public async Task InternalApiInUserCode_ReportsSnap005()
    {
        ImmutableArray<Diagnostic> diagnostics = await GeneratorHarness.RunAnalyzer("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => SnapIt.Internal.SnapFactory.Create("x", new SnapIt.Internal.SnapshotTarget("dir", "name"));
            }
            """);

        await Assert.That(diagnostics.Select(d => d.Id)).IsEquivalentTo(["SNAP005", "SNAP005"], CollectionOrdering.Matching);
        await Assert.That(diagnostics.Select(d => d.GetMessage())).Contains(m => m.Contains("'SnapFactory'"));
    }

    [Test]
    public async Task GeneratedCode_DoesNotReportSnap005()
    {
        ImmutableArray<Diagnostic> diagnostics = await GeneratorHarness.RunAnalyzer("""
            [SnapIt.SnapItOptions(Directory = "Snapshots")]
            public class MyTest
            {
                [TUnit.Core.Test]
                [TUnit.Core.Arguments("a")]
                public Task Method(string p1) => Snap(p1);
            }
            """);

        await Assert.That(diagnostics).IsEmpty();
    }
}
