using Microsoft.CodeAnalysis;

namespace SnapIt.Generator.Tests;

/// <summary>SNAP011: a constant case name in a parameterized test.</summary>
public class CaseNameDiagnosticsTests
{
    private static GeneratorHarness.Result Run(string parameters, string caseName) => GeneratorHarness.Run($$"""
        public class MyTest
        {
            const string Name = "c";

            [TUnit.Core.Test]
            public Task Method({{parameters}}) => Snap("x").WithCaseName({{caseName}});
        }
        """);

    [Test]
    [Arguments("\"after\"")]
    [Arguments("\"\"")]
    [Arguments("Name")]
    [Arguments("nameof(id)")]
    public async Task ConstantCaseName_InParameterizedTest_ReportsSnap011(string caseName)
    {
        GeneratorHarness.Result result = Run("int id", caseName);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single(d => d.Id == "SNAP011");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Warning);
        await Assert.That(diagnostic.GetMessage()).Contains("'Method'");
        await Assert.That(diagnostic.GetMessage()).Contains("WithCaseName($\"after_{id}\")");
    }

    [Test]
    [Arguments("int id", "$\"after_{id}\"")]               // Built from the parameters
    [Arguments("int id", "id.ToString()")]
    [Arguments("", "\"after\"")]                           // No parameters: one case only
    [Arguments("CancellationToken ct", "\"after\"")]       // Excluded from the name
    public async Task OtherCaseNames_DoNotReportSnap011(string parameters, string caseName)
    {
        GeneratorHarness.Result result = Run(parameters, caseName);

        await Assert.That(result.GeneratorDiagnostics.Where(d => d.Id == "SNAP011")).IsEmpty();
    }

    [Test]
    public async Task ConstantCaseName_OverriddenByALaterNonConstant_DoesNotReportSnap011()
    {
        GeneratorHarness.Result result = Run("int id", "\"a\").WithCaseName($\"b{id}\"");

        await Assert.That(result.GeneratorDiagnostics.Where(d => d.Id == "SNAP011")).IsEmpty();
    }

    [Test]
    public async Task HelperWithParameters_DoesNotReportSnap011()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public static class Helper
            {
                public static Task Check(string value) => Snap(value).WithName("Shared").WithCaseName("x");
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
    }
}
