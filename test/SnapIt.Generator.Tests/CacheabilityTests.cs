using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace SnapIt.Generator.Tests;

/// <summary>Checks that unrelated edits are served from the incremental generator cache.</summary>
public class CacheabilityTests
{
    private const string Tests = """
        global using static SnapIt.Snapshot;
        global using System.Threading.Tasks;

        public class MyTest
        {
            [TUnit.Core.Test]
            public Task Method() => Snap("x");
        }
        """;

    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default
        .WithLanguageVersion(LanguageVersion.Preview)
        .WithFeatures([new("InterceptorsNamespaces", "SnapIt.Generated")]);

    [Test]
    public async Task EditInAnotherFile_ReusesCachedCallsAndOutput()
    {
        SyntaxTree tests = CSharpSyntaxTree.ParseText(Tests, ParseOptions, @"C:\repo\tests\MyTests.cs");
        SyntaxTree other = CSharpSyntaxTree.ParseText("public class Other { }", ParseOptions, @"C:\repo\tests\Other.cs");
        CSharpCompilation compilation = CSharpCompilation.Create(
            "TestAssembly",
            [tests, other],
            [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Append(typeof(Snapshot).Assembly.Location)
                .Append(typeof(TestAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new SnapGenerator().AsSourceGenerator()],
            parseOptions: ParseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(compilation);

        // Edit only the unrelated file
        CSharpCompilation edited = compilation.ReplaceSyntaxTree(
            other, CSharpSyntaxTree.ParseText("public class Other { public int Value; }", ParseOptions, @"C:\repo\tests\Other.cs"));
        GeneratorRunResult result = driver.RunGenerators(edited).GetRunResult().Results.Single();

        ImmutableArray<IncrementalGeneratorRunStep> calls = result.TrackedSteps["SnapCalls"];
        IEnumerable<IncrementalStepRunReason> callReasons = calls.SelectMany(s => s.Outputs).Select(o => o.Reason);
        IEnumerable<IncrementalStepRunReason> outputReasons = result.TrackedOutputSteps
            .SelectMany(s => s.Value)
            .SelectMany(s => s.Outputs)
            .Select(o => o.Reason);

        Console.WriteLine("SnapCalls: " + string.Join(", ", callReasons));
        Console.WriteLine("Outputs:   " + string.Join(", ", outputReasons));

        await Assert.That(callReasons).All().Satisfy(r => r.IsIn(IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged));
        await Assert.That(outputReasons).All().Satisfy(r => r.IsIn(IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged));
    }

    [Test]
    public async Task EditInOneSnapFile_ReemitsOnlyThatFile()
    {
        SyntaxTree first = CSharpSyntaxTree.ParseText(Tests, ParseOptions, @"C:\repo\tests\FirstTests.cs");
        SyntaxTree second = CSharpSyntaxTree.ParseText(
            "public class SecondTest { [TUnit.Core.Test] public Task Method() => Snap(\"y\"); }",
            ParseOptions,
            @"C:\repo\tests\SecondTests.cs");
        CSharpCompilation compilation = CSharpCompilation.Create(
            "TestAssembly",
            [first, second],
            [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Append(typeof(Snapshot).Assembly.Location)
                .Append(typeof(TestAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new SnapGenerator().AsSourceGenerator()],
            parseOptions: ParseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(compilation);

        // A comment changes the file's checksum, so the interceptable locations of its calls change
        CSharpCompilation edited = compilation.ReplaceSyntaxTree(
            first, CSharpSyntaxTree.ParseText(Tests + "\n// edited", ParseOptions, @"C:\repo\tests\FirstTests.cs"));
        GeneratorRunResult result = driver.RunGenerators(edited).GetRunResult().Results.Single();

        IncrementalStepRunReason[] fileReasons =
        [
            .. result.TrackedSteps["InterceptorFiles"].SelectMany(s => s.Outputs).Select(o => o.Reason),
        ];

        Console.WriteLine("InterceptorFiles: " + string.Join(", ", fileReasons));

        // The call sites have no source positions, so their file is not emitted again
        IEnumerable<IncrementalStepRunReason> callSiteReasons = result.TrackedSteps["CallSites"].SelectMany(s => s.Outputs).Select(o => o.Reason);
        await Assert.That(callSiteReasons).All().Satisfy(r => r.IsIn(IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged));

        await Assert.That(result.GeneratedSources.Count(s => s.HintName.StartsWith("SnapIt.Interceptors."))).IsEqualTo(2);
        await Assert.That(fileReasons.Count(r => r == IncrementalStepRunReason.Modified)).IsEqualTo(1);
        await Assert.That(fileReasons.Count(r => r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged)).IsEqualTo(1);
    }
}
