using Microsoft.CodeAnalysis;

namespace SnapIt.Generator.Tests;

/// <summary>
/// A project has more than one source file: one interceptor file for each (design.md §12), and
/// SNAP007 compares the calls of all files in one snapshot directory.
/// </summary>
public class MultipleFilesTests
{
    private static string Test(string @namespace, string text) =>
        $$"""namespace {{@namespace}} { public class MyTest { [TUnit.Core.Test] public Task Method() => Snap("{{text}}"); } }""";

    [Test]
    public async Task SameClassNameInAnotherFileOfTheSameFolder_ReportsSnap007_OnTheLaterFile()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run(
        [
            (@"C:\repo\tests\B.cs", Test("B", "b")),
            (@"C:\repo\tests\A.cs", Test("A", "a")),
        ]);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("SNAP007");
        await Assert.That(diagnostic.Location.GetLineSpan().Path).IsEqualTo(@"C:\repo\tests\B.cs");
        await Assert.That(diagnostic.GetMessage()).Contains("A.cs(1,");
    }

    [Test]
    public async Task SameFileNameInAnotherFolder_HasItsOwnSnapshotDirectory_AndItsOwnInterceptorFile()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run(
        [
            (@"C:\repo\tests\MyTests.cs", Test("A", "a")),
            (@"C:\repo\tests\sub\MyTests.cs", Test("B", "b")),
        ]);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedFiles.Length).IsEqualTo(2);
        await Assert.That(result.GeneratedFiles.Distinct(StringComparer.OrdinalIgnoreCase).Count()).IsEqualTo(2);
        await Assert.That(result.GeneratedSource!).Contains(@"C:\\repo\\tests\\sub");
    }

    [Test]
    public async Task GlobalDirectory_KeepsTheFolderOfEachFile_SoOnlyTheSameFolderCollides()
    {
        (string, string)[] files =
        [
            (@"C:\repo\tests\Options.cs", """[assembly: SnapIt.SnapItGlobalOptions(Directory = "Snapshots")]"""),
            (@"C:\repo\tests\A.cs", Test("A", "a")),
            (@"C:\repo\tests\sub\B.cs", Test("B", "b")),
        ];

        GeneratorHarness.Result separate = GeneratorHarness.Run(files);
        GeneratorHarness.Result together = GeneratorHarness.Run([.. files, (@"C:\repo\tests\sub\C.cs", Test("C", "c"))]);

        await Assert.That(separate.GeneratorDiagnostics).IsEmpty();
        await Assert.That(together.GeneratorDiagnostics.Single().Id).IsEqualTo("SNAP007");
        await Assert.That(together.GeneratorDiagnostics.Single().Location.GetLineSpan().Path).IsEqualTo(@"C:\repo\tests\sub\C.cs");
    }
}
