using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace SnapIt.Generator;

/// <summary>
/// Intercepts <c>Snap(...)</c> calls and bakes the snapshot file location and name in at compile
/// time (design.md §4).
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

        // Per-call diagnostics
        context.RegisterSourceOutput(calls.Where(static c => !c.IsGenerated), static (spc, call) =>
        {
            Diagnostic diagnostic = call.MissingName
                ? Diagnostic.Create(Diagnostics.MissingName, LocationOf(call))
                : Diagnostic.Create(Diagnostics.UnsupportedFramework, LocationOf(call), call.UnsupportedFramework, call.UnsupportedRequirement);
            spc.ReportDiagnostic(diagnostic);
        });

        context.RegisterSourceOutput(calls.Where(static c => c.IsGenerated && c.TypeWithoutToString is not null), static (spc, call) =>
        {
            spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.MissingToString, LocationOf(call), call.TypeWithoutToString));
        });

        context.RegisterSourceOutput(calls.Where(static c => c.IsGenerated && c.ParametersWithoutToString.Length > 0), static (spc, call) =>
        {
            foreach (string line in call.ParametersWithoutToString.Split('\n'))
            {
                string[] parts = line.Split('\t');
                spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.ParameterWithoutToString, LocationOf(call), parts[0], parts[1]));
            }
        });

        context.RegisterSourceOutput(calls.Where(static c => c.IsGenerated && c.JoinedCollectionType is not null), static (spc, call) =>
        {
            spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.JoinedCollection, LocationOf(call), call.JoinedCollectionType));
        });

        context.RegisterSourceOutput(calls.Where(static c => c.IsGenerated && c.HasConstantCaseName), static (spc, call) =>
        {
            spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.ConstantCaseName, LocationOf(call), call.MethodName));
        });

        context.RegisterSourceOutput(calls.Where(static c => c.IsDiscarded), static (spc, call) =>
        {
            spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.DiscardedResult, LocationOf(call)));
        });

        // SNAP006: calls that cannot be intercepted, for example because of another generator's types
        IncrementalValuesProvider<UnresolvedSnap> unresolved = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => SnapCallParser.IsCandidate(node),
                static (ctx, ct) => SnapCallParser.TryFindUnresolved(ctx, ct))
            .Where(static call => call is not null)
            .Select(static (call, _) => call!);

        context.RegisterSourceOutput(unresolved, static (spc, call) =>
        {
            Location location = Location.Create(call.FilePath, call.Span, call.LineSpan);
            spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.UnresolvedSnap, location, call.MethodName));
        });

        // SNAP003 needs all calls of a method together
        IncrementalValueProvider<ImmutableArray<SnapCall>> unnamedTestCalls = calls
            .Where(static c => c.IsUnnamedTestCall)
            .Collect();

        context.RegisterSourceOutput(unnamedTestCalls, static (spc, calls) =>
        {
            foreach (IGrouping<string, SnapCall> method in calls.GroupBy(c => c.MethodKey).Where(g => g.Count() > 1))
            {
                // The first call keeps the default name; every later one is reported
                foreach (SnapCall call in method.OrderBy(c => c.FilePath, System.StringComparer.Ordinal).ThenBy(c => c.Span.Start).Skip(1))
                {
                    spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.DuplicateSnap, LocationOf(call), call.MethodName));
                }
            }
        });

        IncrementalValueProvider<(ImmutableArray<SnapCall> Left, ProjectSettings Right)> generated = calls
            .Where(static c => c.IsGenerated)
            .Collect()
            .Combine(settings);

        context.RegisterSourceOutput(generated, static (spc, input) =>
        {
            if (!input.Left.IsEmpty)
            {
                spc.AddSource("SnapIt.Interceptors.g.cs", InterceptorEmitter.Emit(input.Left, input.Right));
            }
        });

        // SNAP007 needs every call and the directory options together
        context.RegisterSourceOutput(generated, static (spc, input) =>
        {
            foreach ((SnapCall call, SnapCall other) in NameCollisions.Find(input.Left, input.Right))
            {
                spc.ReportDiagnostic(Diagnostic.Create(
                    Diagnostics.NameCollision, LocationOf(call), [LocationOf(other)], call.StaticName, other.DisplayLocation));
            }
        });
    }

    private static Location LocationOf(SnapCall call) => Location.Create(call.FilePath, call.Span, call.LineSpan);
}
