using Microsoft.CodeAnalysis;

namespace SnapIt.Generator.Tests;

/// <summary>
/// Generator diagnostics point into the user's syntax tree, so the compiler applies
/// <c>#pragma warning disable</c> and per-file .editorconfig severities to them.
/// </summary>
public class DiagnosticLocationTests
{
    [Test]
    [Arguments("SNAP002", "public class Plain; public class MyTest { [TUnit.Core.Test] public Task M() => Snap(new Plain()); }")]
    [Arguments("SNAP003", "public class MyTest { [TUnit.Core.Test] public async Task M() { await Snap(\"a\"); await Snap(\"b\"); } }")]
    [Arguments("SNAP006", "public partial class Generated; public class MyTest { [TUnit.Core.Test] public Task M() => Snap(Generated.Value); }")]
    [Arguments("SNAP007", "namespace A { public class MyTest { [TUnit.Core.Test] public Task M() => Snap(\"a\"); } } namespace B { public class MyTest { [TUnit.Core.Test] public Task M() => Snap(\"b\"); } }")]
    [Arguments("SNAP014", "public class MyTest { [TUnit.Core.Test] public Task M() => Snap($\"{new System.Exception()}\"); }")]
    public async Task Diagnostic_IsLocatedInSourceTree(string id, string source)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run(source);

        Diagnostic diagnostic = result.GeneratorDiagnostics.First(d => d.Id == id);
        string[] trees = [.. diagnostic.AdditionalLocations.Prepend(diagnostic.Location).Select(l => l.SourceTree?.FilePath ?? "(no tree)")];

        await Assert.That(trees).All().Satisfy(path => path.IsEqualTo(@"C:\repo\tests\MyTests.cs"));
    }
}
