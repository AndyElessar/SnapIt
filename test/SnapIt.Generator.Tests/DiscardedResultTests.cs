using Microsoft.CodeAnalysis;

namespace SnapIt.Generator.Tests;

/// <summary>SNAP009: a Snap chain whose result is thrown away never compares (design.md §3, §4).</summary>
public class DiscardedResultTests
{
    private static GeneratorHarness.Result Run(string member) => GeneratorHarness.Run($$"""
        public class MyTest
        {
            [TUnit.Core.Test]
            {{member}}
        }
        """);

    [Test]
    [Arguments("public void M() { Snap(\"x\"); }")]
    [Arguments("public void M() { Snap(\"x\").Split(); }")]
    [Arguments("public async Task M() { Snap(\"x\"); await Task.Yield(); }")]
    [Arguments("public void M() => Snap(\"x\");")]
    [Arguments("public void M() { System.Action a = () => Snap(\"x\"); a(); }")]
    [Arguments("public void M() { _ = Snap(\"x\"); }")]
    [Arguments("public void M() { SnapLines([\"a\"]); }")]
    [Arguments("public void M() { Snap(new System.IO.StringReader(\"x\")).WithCancellation(default); }")]
    public async Task DiscardedResult_ReportsSnap009(string member)
    {
        GeneratorHarness.Result result = Run(member);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single(d => d.Id == "SNAP009");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        await Assert.That(diagnostic.GetMessage()).Contains("never runs");
        await Assert.That(diagnostic.Location.GetLineSpan().StartLinePosition.Line).IsEqualTo(3);
    }

    [Test]
    [Arguments("public Task M() => Snap(\"x\");")]
    [Arguments("public Task M() { return Snap(\"x\").Split(); }")]
    [Arguments("public async Task M() { await Snap(\"x\"); }")]
    [Arguments("public async Task M() { await Snap(new System.IO.StringReader(\"x\")).WithCancellation(default); }")]
    [Arguments("public Task M() { Task t = Snap(\"x\"); return t; }")]
    [Arguments("public Task M() { System.Func<Task> f = () => Snap(\"x\"); return f(); }")]
    public async Task UsedResult_DoesNotReportSnap009(string member)
    {
        GeneratorHarness.Result result = Run(member);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
    }
}
