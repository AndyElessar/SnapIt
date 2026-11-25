using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace SnapIt.Generator.Tests;

/// <summary>Runs <see cref="SnapGenerator"/> against an in-memory compilation.</summary>
internal static class GeneratorHarness
{
    public sealed record Result(
        string? GeneratedSource,
        ImmutableArray<Diagnostic> GeneratorDiagnostics,
        ImmutableArray<Diagnostic> CompilationErrors);

    public static Result Run(string source)
    {
        var parseOptions = CSharpParseOptions.Default
            .WithLanguageVersion(LanguageVersion.Preview)
            .WithFeatures([new("InterceptorsNamespaces", "SnapIt.Generated")]);

        var usings = "global using static SnapIt.Snapshot;\nglobal using System;\nglobal using System.Threading;\nglobal using System.Threading.Tasks;\n";

        var compilation = CSharpCompilation.Create(
            "TestAssembly",
            [
                CSharpSyntaxTree.ParseText(usings, parseOptions, @"C:\repo\tests\Usings.cs"),
                CSharpSyntaxTree.ParseText(source, parseOptions, @"C:\repo\tests\MyTests.cs"),
            ],
            References(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new SnapGenerator().AsSourceGenerator()],
            parseOptions: parseOptions);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics);

        var generated = driver.GetRunResult().GeneratedTrees.SingleOrDefault()?.ToString();
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();

        return new Result(generated, generatorDiagnostics, errors);
    }

    private static IEnumerable<MetadataReference> References()
    {
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);

        return trusted
            .Append(typeof(Snapshot).Assembly.Location)
            .Append(typeof(TUnit.Core.TestAttribute).Assembly.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => MetadataReference.CreateFromFile(path));
    }
}
