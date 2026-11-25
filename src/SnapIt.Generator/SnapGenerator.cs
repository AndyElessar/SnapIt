using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace SnapIt.Generator;

/// <summary>
/// Intercepts <c>Snap(...)</c> calls in test methods and bakes the snapshot file location and
/// name in at compile time (design.md §4).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class SnapGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<SnapCall> calls = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => SnapCallParser.IsCandidate(node),
                static (ctx, ct) => SnapCallParser.TryParse(ctx, ct))
            .Where(static call => call is not null)
            .Select(static (call, _) => call!)
            .WithTrackingName("SnapCalls");

        // Small, equatable values are selected first so unrelated edits do not rerun the output
        IncrementalValueProvider<string> projectDirectory = context.AnalyzerConfigOptionsProvider
            .Select(static (options, _) =>
                options.GlobalOptions.TryGetValue("build_property.ProjectDir", out string? value) ? value : "");

        IncrementalValueProvider<string?> globalDirectory = context.CompilationProvider
            .Select(static (compilation, _) =>
                ProjectSettings.ReadDirectory(compilation.Assembly.GetAttributes(), ProjectSettings.GlobalOptionsAttribute));

        IncrementalValueProvider<ProjectSettings> settings = projectDirectory
            .Combine(globalDirectory)
            .Select(static (pair, _) => new ProjectSettings(pair.Left, pair.Right));

        context.RegisterSourceOutput(calls.Where(static c => c.UnsupportedFramework.Length > 0), static (spc, call) =>
        {
            Location location = Location.Create(call.FilePath, call.Span, call.LineSpan);
            spc.ReportDiagnostic(Diagnostic.Create(
                Diagnostics.UnsupportedFramework, location, call.UnsupportedFramework, call.UnsupportedRequirement));
        });

        IncrementalValueProvider<(ImmutableArray<SnapCall> Left, ProjectSettings Right)> supported = calls
            .Where(static c => c.UnsupportedFramework.Length == 0)
            .Collect()
            .Combine(settings);

        context.RegisterSourceOutput(supported, static (spc, input) =>
        {
            if (!input.Left.IsEmpty)
            {
                spc.AddSource("SnapIt.Interceptors.g.cs", InterceptorEmitter.Emit(input.Left, input.Right));
            }
        });
    }
}
