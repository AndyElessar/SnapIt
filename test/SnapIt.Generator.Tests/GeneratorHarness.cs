using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace SnapIt.Generator.Tests;

/// <summary>Runs <see cref="SnapGenerator"/> against an in-memory compilation.</summary>
internal static class GeneratorHarness
{
    public const string ProjectDirectory = @"C:\repo\";

    /// <summary>
    /// Replaces the data of each <c>InterceptsLocation</c> attribute in a snapshot of generated code. The data
    /// ends with the file name, and Roslyn takes it from a Windows path such as <c>C:\repo\tests\MyTests.cs</c>
    /// only on Windows; on other systems it is the whole path. The comment after the attribute keeps the position.
    /// </summary>
    public static Replacement LocationData { get; } =
        new(new Regex(@"InterceptsLocation\(1, ""[^""]+""\)"), @"InterceptsLocation(1, ""<data>"")");

    private const string HookHintName = "SnapIt.TestingPlatformBuilderHook.g.cs";
    private const string CallSitesHintName = "SnapIt.CallSites.g.cs";

    /// <param name="GeneratedSource">The interceptors; null when there are none. For several source files: their interceptor files, joined in path order.</param>
    /// <param name="GeneratedFiles">The file names of the interceptor files, one for each source file that has calls.</param>
    /// <param name="HookSource">The testing platform hook for <c>--snapit-accept</c>; null when it is not emitted.</param>
    /// <param name="CallSitesSource">The call sites for <c>--snapit-track</c>; null when the project has no calls.</param>
    /// <param name="Output">The compilation including generated code.</param>
    public sealed record Result(
        string? GeneratedSource,
        ImmutableArray<string> GeneratedFiles,
        string? HookSource,
        string? CallSitesSource,
        ImmutableArray<Diagnostic> GeneratorDiagnostics,
        ImmutableArray<Diagnostic> CompilationErrors,
        Compilation Output)
    {
        /// <summary>Compiler warnings reported inside generated code.</summary>
        public ImmutableArray<Diagnostic> GeneratedCodeWarnings =>
        [
            .. Output.GetDiagnostics().Where(d =>
                d.Severity == DiagnosticSeverity.Warning
                && d.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true),
        ];
    }

    /// <summary>Runs the generator, then <see cref="InternalApiAnalyzer"/> on the compilation including generated code.</summary>
    public static async Task<ImmutableArray<Diagnostic>> RunAnalyzer(string source)
    {
        Result result = Run(source);
        CompilationWithAnalyzers analyzers = result.Output.WithAnalyzers([new InternalApiAnalyzer()]);
        return await analyzers.GetAnalyzerDiagnosticsAsync();
    }

    /// <param name="source">Test source, compiled as <c>C:\repo\tests\MyTests.cs</c>.</param>
    /// <param name="projectDirectory">Value of <c>build_property.ProjectDir</c>; null leaves it unset.</param>
    /// <param name="testingPlatform">False compiles without a reference to Microsoft.Testing.Platform.</param>
    /// <param name="targetFramework">Value of <c>build_property.TargetFramework</c>; null leaves it unset.</param>
    /// <param name="targetFrameworks">Value of <c>build_property.SnapItProjectTargetFrameworks</c>; null leaves it unset.</param>
    public static Result Run(
        string source, string? projectDirectory = ProjectDirectory, bool testingPlatform = true, string? targetFramework = null, string? targetFrameworks = null) =>
        Run([(@"C:\repo\tests\MyTests.cs", source)], projectDirectory, testingPlatform, targetFramework, targetFrameworks);

    /// <summary>Runs the generator on several source files, each with its full path.</summary>
    public static Result Run(
        (string Path, string Source)[] files, string? projectDirectory = ProjectDirectory, bool testingPlatform = true, string? targetFramework = null, string? targetFrameworks = null)
    {
        CSharpParseOptions parseOptions = CSharpParseOptions.Default
            .WithLanguageVersion(LanguageVersion.Preview)
            .WithFeatures([new("InterceptorsNamespaces", "SnapIt.Generated")]);

        string usings = "global using static SnapIt.Snapshot;\nglobal using System;\nglobal using System.Threading;\nglobal using System.Threading.Tasks;\n";

        CSharpCompilation compilation = CSharpCompilation.Create(
            "TestAssembly",
            [
                CSharpSyntaxTree.ParseText(usings, parseOptions, @"C:\repo\tests\Usings.cs"),
                .. files.Select(file => CSharpSyntaxTree.ParseText(file.Source, parseOptions, file.Path)),
            ],
            References(testingPlatform),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        Dictionary<string, string> globalOptions = [];
        if (projectDirectory is not null)
        {
            globalOptions["build_property.ProjectDir"] = projectDirectory;
        }

        if (targetFramework is not null)
        {
            globalOptions["build_property.TargetFramework"] = targetFramework;
        }

        if (targetFrameworks is not null)
        {
            globalOptions["build_property.SnapItProjectTargetFrameworks"] = targetFrameworks;
        }

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new SnapGenerator().AsSourceGenerator()],
            parseOptions: parseOptions,
            optionsProvider: new OptionsProvider(globalOptions));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out ImmutableArray<Diagnostic> generatorDiagnostics);

        ImmutableArray<SyntaxTree> trees = driver.GetRunResult().GeneratedTrees;
        SyntaxTree[] interceptors = [.. trees.Where(tree => !IsHook(tree) && !IsCallSites(tree)).OrderBy(tree => tree.FilePath, StringComparer.Ordinal)];
        string? generated = interceptors.Length == 0 ? null : string.Join("\n", interceptors.Select(tree => tree.ToString()));
        string? hook = trees.SingleOrDefault(IsHook)?.ToString();
        string? callSites = trees.SingleOrDefault(IsCallSites)?.ToString();
        ImmutableArray<Diagnostic> errors = [.. output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)];

        return new Result(generated, [.. interceptors.Select(tree => Path.GetFileName(tree.FilePath))], hook, callSites, generatorDiagnostics, errors, output);
    }

    private static bool IsHook(SyntaxTree tree) => tree.FilePath.EndsWith(HookHintName, StringComparison.Ordinal);

    private static bool IsCallSites(SyntaxTree tree) => tree.FilePath.EndsWith(CallSitesHintName, StringComparison.Ordinal);

    private static IEnumerable<MetadataReference> References(bool testingPlatform)
    {
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);

        return trusted
            .Append(typeof(Snapshot).Assembly.Location)
            .Append(typeof(TUnit.Core.TestAttribute).Assembly.Location)
            .Where(path => testingPlatform || !Path.GetFileName(path).StartsWith("Microsoft.Testing.Platform", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => MetadataReference.CreateFromFile(path));
    }

    private sealed class OptionsProvider(Dictionary<string, string> globalOptions) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(globalOptions);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Options.Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Options.Empty;
    }

    private sealed class Options(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public static readonly Options Empty = new([]);

        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) =>
            values.TryGetValue(key, out value);
    }
}
