using Microsoft.CodeAnalysis;

namespace SnapIt.Generator.Tests;

/// <summary>SNAP006 (cannot intercept), SNAP007 (same snapshot file) and SNAP008 (parameter without ToString).</summary>
public class CollisionDiagnosticsTests
{
    private static string[] Ids(GeneratorHarness.Result result, string id) =>
        [.. result.GeneratorDiagnostics.Where(d => d.Id == id).Select(d => d.GetMessage())];

    // SNAP006

    [Test]
    public async Task ArgumentTypeFromAnotherGenerator_ReportsSnap006()
    {
        // Generated.Value is added by another generator, so this generator cannot bind the call
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public partial class Generated;

            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap(Generated.Value);
            }
            """);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single(d => d.Id == "SNAP006");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        await Assert.That(diagnostic.GetMessage()).Contains("Snap((object)value)");
    }

    [Test]
    public async Task CastToObject_IsIntercepted()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public partial class Generated;

            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap((object)Generated.Value);
            }
            """);

        await Assert.That(Ids(result, "SNAP006")).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("Snap0(object? arg0)");
    }

    [Test]
    public async Task OtherSnapMethods_AreIgnored()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                static Task Snap(int a, int b) => Task.CompletedTask;

                [TUnit.Core.Test]
                public Task Method() => Snap(1, 2);
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
    }

    // SNAP007

    [Test]
    public async Task SameClassNameInAnotherNamespace_ReportsSnap007()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            namespace A { public class MyTest { [TUnit.Core.Test] public Task Method() => Snap("a"); } }
            namespace B { public class MyTest { [TUnit.Core.Test] public Task Method() => Snap("b"); } }
            """);

        string message = Ids(result, "SNAP007").Single();
        await Assert.That(message).Contains("'MyTest.Method'");
        await Assert.That(message).Contains("MyTests.cs(1,");
    }

    [Test]
    public async Task OverloadsWithTheSameParameterNames_ReportSnap007()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test, TUnit.Core.Arguments(1)] public Task Method(int value) => Snap("a");
                [TUnit.Core.Test, TUnit.Core.Arguments(1L)] public Task Method(long value) => Snap("b");
            }
            """);

        await Assert.That(Ids(result, "SNAP007").Single()).Contains("'MyTest.Method@value=…'");
    }

    [Test]
    public async Task SameFileName_InAnyCase_ReportsSnap007()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test] public Task First() => Snap("a").WithName("Shared");
                [TUnit.Core.Test] public Task Second() => Snap("b").WithName("shared");
            }
            """);

        await Assert.That(Ids(result, "SNAP007")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ConstantNames_AreSanitizedBeforeComparing()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                const string Name = "a b";

                [TUnit.Core.Test] public Task First() => Snap("a").WithName(Name);
                [TUnit.Core.Test] public Task Second() => Snap("b").WithName("a/b");
            }
            """);

        await Assert.That(Ids(result, "SNAP007").Single()).Contains("'a_b'");
    }

    [Test]
    public async Task GlobalDirectory_PutsClassesOfOneFolderTogether()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            [assembly: SnapIt.SnapItGlobalOptions(Directory = "Snapshots")]
            namespace A { public class MyTest { [TUnit.Core.Test] public Task Method() => Snap("a"); } }
            namespace B
            {
                [SnapIt.SnapItOptions(Directory = "Other")]
                public class MyTest { [TUnit.Core.Test] public Task Method() => Snap("b"); }
            }
            """);

        // B appends its own directory, so only A uses Snapshots/ itself
        await Assert.That(Ids(result, "SNAP007")).IsEmpty();
    }

    [Test]
    public async Task DifferentNames_DoNotReportSnap007()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test, TUnit.Core.Arguments(1)] public Task Method(int a) => Snap("a");
                [TUnit.Core.Test, TUnit.Core.Arguments(1)] public Task Method(int a, int b) => Snap("b");
                [TUnit.Core.Test] public Task Named(string name) => Snap("c").WithName(name);
                [TUnit.Core.Test] public Task Named2(string name) => Snap("d").WithName(name);
                [TUnit.Core.Test] public Task Parts() => Snap("e").WithCaseName("one");
                [TUnit.Core.Test] public Task Parts2() => Snap("f").WithName("MyTest.Parts").WithCaseName("two");
            }
            """);

        await Assert.That(Ids(result, "SNAP007")).IsEmpty();
    }

    [Test]
    public async Task UnnamedCallsInOneMethod_AreOnlyReportedAsSnap003()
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

        await Assert.That(result.GeneratorDiagnostics.Select(d => d.Id)).IsEquivalentTo(["SNAP003"], CollectionOrdering.Matching);
    }

    // SNAP008

    [Test]
    [Arguments("Plain", "Plain")]
    [Arguments("Plain[]", "Plain")]
    [Arguments("System.Collections.Generic.List<Plain>", "Plain")]
    public async Task ParameterTypeWithoutToString_ReportsSnap008(string parameterType, string reportedType)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public class Plain { }
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method({{parameterType}} item) => Snap("x");
            }
            """);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single(d => d.Id == "SNAP008");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Warning);
        await Assert.That(diagnostic.GetMessage()).Contains($"Parameter 'item' of type '{reportedType}'");
    }

    [Test]
    [Arguments("int")]
    [Arguments("string")]
    [Arguments("int[]")]
    [Arguments("object")]
    [Arguments("System.DayOfWeek")]
    [Arguments("Rec")]
    public async Task ParameterTypeWithToString_DoesNotReportSnap008(string parameterType)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public record Rec(int A);
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method({{parameterType}} item) => Snap("x");
            }
            """);

        await Assert.That(Ids(result, "SNAP008")).IsEmpty();
    }

    [Test]
    public async Task WithCaseName_SilencesSnap008()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class Plain { public string Id = ""; }
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method(Plain item) => Snap("x").WithCaseName(item.Id);
            }
            """);

        await Assert.That(Ids(result, "SNAP008")).IsEmpty();
    }

    [Test]
    public async Task Snap008_SuggestsWithCaseName()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class Plain { }
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method(Plain item) => Snap("x");
            }
            """);

        await Assert.That(Ids(result, "SNAP008").Single()).Contains("WithCaseName");
    }
}
