using Microsoft.CodeAnalysis;

namespace SnapIt.Generator.Tests;

/// <summary>SNAP010: a string collection passed to Snap is joined without separators (design.md §4, §5).</summary>
public class JoinedCollectionTests
{
    private static GeneratorHarness.Result Run(string snap) => GeneratorHarness.Run($$"""
        using System.Collections.Generic;
        using System.Linq;

        public class MyTest
        {
            static IEnumerable<string> Tokens() { yield return "a"; }
            static async IAsyncEnumerable<string> AsyncTokens() { await Task.Yield(); yield return "a"; }

            [TUnit.Core.Test]
            public Task M() => {{snap}};
        }
        """);

    [Test]
    [Arguments("Snap(new[] { \"a\", \"b\" })", "string[]")]
    [Arguments("Snap(new List<string> { \"a\" })", "System.Collections.Generic.List<string>")]
    [Arguments("Snap(System.IO.File.ReadAllLines(\"x\"))", "string[]")]
    [Arguments("Snap((IReadOnlyList<string>)new List<string>())", "System.Collections.Generic.IReadOnlyList<string>")]
    [Arguments("Snap(new List<string>()).Split()", "System.Collections.Generic.List<string>")]
    [Arguments("Snap(System.IO.File.ReadLines(\"x\"))", "File.ReadLines(...)")]                  // Exactly IEnumerable<string>, but lines
    [Arguments("Snap(System.IO.File.ReadLinesAsync(\"x\"))", "File.ReadLinesAsync(...)")]        // The asynchronous overload
    public async Task ConcreteCollection_ReportsSnap010(string snap, string type)
    {
        GeneratorHarness.Result result = Run(snap);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("SNAP010");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Warning);
        await Assert.That(diagnostic.GetMessage()).Contains($"'{type}'");
        await Assert.That(diagnostic.GetMessage()).Contains("SnapLines");
        // A warning only: the call is still intercepted
        await Assert.That(result.GeneratedSource).IsNotNull();
    }

    [Test]
    [Arguments("Snap(Tokens())")]                                         // An iterator streams tokens
    [Arguments("Snap(new[] { 1 }.Select(i => i.ToString()))")]            // LINQ
    [Arguments("Snap((IEnumerable<string>)new[] { \"a\" })")]             // Joined on purpose
    [Arguments("Snap((IEnumerable<string>)System.IO.File.ReadLines(\"x\"))")]
    [Arguments("Snap(AsyncTokens())")]                                    // An asynchronous token stream
    [Arguments("SnapLines(System.IO.File.ReadLines(\"x\"))")]
    [Arguments("Snap(new[] { \"a\".AsMemory() })")]                       // ReadOnlyMemory fragments
    [Arguments("SnapLines(new[] { \"a\", \"b\" })")]                      // Lines
    public async Task TokenStreamsAndLines_DoNotReportSnap010(string snap)
    {
        GeneratorHarness.Result result = Run(snap);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
    }

    [Test]
    public async Task AsyncSnapLines_IsIntercepted()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            using System.Collections.Generic;

            public class MyTest
            {
                static async IAsyncEnumerable<string> Lines() { await Task.Yield(); yield return "a"; }

                [TUnit.Core.Test]
                public Task M() => SnapLines(Lines()).Exclude(l => l.IsEmpty);
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains(
            "global::SnapIt.AsyncLineSnap Snap0(global::System.Collections.Generic.IAsyncEnumerable<string> arg0)");
        await Assert.That(result.GeneratedSource!).Contains("SnapFactory.CreateLines(arg0, ");
    }
}
