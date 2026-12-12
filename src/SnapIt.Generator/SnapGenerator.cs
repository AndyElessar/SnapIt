using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using PolyType.Roslyn;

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
        // One semantic pass per candidate decides both an interceptable call and SNAP006
        IncrementalValuesProvider<ParsedSnap> parsed = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => SnapCallParser.IsCandidate(node),
                static (ctx, ct) => SnapCallParser.Parse(ctx, ct))
            .Where(static p => p is not null)
            .Select(static (p, _) => p!);

        IncrementalValuesProvider<SnapCall> calls = parsed
            .Where(static p => p.Call is not null)
            .Select(static (p, _) => p.Call!)
            .WithTrackingName("SnapCalls");

        // Small, equatable values are selected first so unrelated edits do not rerun the output
        IncrementalValueProvider<string> projectDirectory = context.AnalyzerConfigOptionsProvider
            .Select(static (options, _) =>
                options.GlobalOptions.TryGetValue("build_property.ProjectDir", out string? value) ? value : "");

        IncrementalValueProvider<string> targetFramework = context.AnalyzerConfigOptionsProvider
            .Select(static (options, _) =>
                options.GlobalOptions.TryGetValue("build_property.TargetFramework", out string? value) ? value : "");

        IncrementalValueProvider<string> targetFrameworks = context.AnalyzerConfigOptionsProvider
            .Select(static (options, _) =>
                options.GlobalOptions.TryGetValue("build_property.SnapItProjectTargetFrameworks", out string? value) ? value : "");

        // Assembly attributes target the compilation unit; this avoids reading them on every edit
        IncrementalValueProvider<(string? Directory, VariantOptions Variants)> globalOptions = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                ProjectSettings.GlobalOptionsAttribute,
                static (node, _) => node is CompilationUnitSyntax,
                static (ctx, _) => (
                    Directory: ProjectSettings.ReadDirectory(ctx.Attributes, ProjectSettings.GlobalOptionsAttribute),
                    Variants: VariantOptions.Read(ctx.Attributes, ProjectSettings.GlobalOptionsAttribute)))
            .Collect()
            .Select(static (options, _) => (
                options.Select(static o => o.Directory).FirstOrDefault(static d => d is not null),
                options.Aggregate(default(VariantOptions), static (variants, o) => variants.Or(o.Variants))));

        IncrementalValueProvider<ProjectSettings> settings = projectDirectory
            .Combine(targetFramework)
            .Combine(targetFrameworks)
            .Combine(globalOptions)
            .Select(static (pair, _) => new ProjectSettings(
                pair.Left.Left.Left, pair.Right.Directory, pair.Left.Left.Right, pair.Right.Variants, pair.Left.Right));

        // Per-call diagnostics
        Report(context, calls.SelectMany(static (call, _) => Diagnostics.ForCall(call)));

        // SNAP006: calls that cannot be intercepted, for example because of another generator's types
        Report(context, parsed
            .Where(static p => p.Unresolved is not null)
            .Select(static (p, _) => new DiagnosticInfo(Diagnostics.UnresolvedSnap, p.Unresolved!.Source, p.Unresolved.MethodName)));

        // SNAP003 needs all calls of a method together
        Report(context, calls
            .Where(static c => c.IsUnnamedTestCall)
            .Collect()
            .SelectMany(static (calls, _) => calls
                .GroupBy(static c => c.MethodKey)
                .Where(static g => g.Count() > 1)
                // The first call keeps the default name; every later one is reported
                .SelectMany(static g => g.OrderBy(static c => c.FilePath, System.StringComparer.Ordinal).ThenBy(static c => c.Span.Start).Skip(1))
                .Select(static c => new DiagnosticInfo(Diagnostics.DuplicateSnap, c.Source, c.MethodName, c.EntryName))));

        IncrementalValueProvider<(ImmutableArray<SnapCall> Left, ProjectSettings Right)> generated = calls
            .Where(static c => c.IsGenerated)
            .Collect()
            .Combine(settings);

        // SNAP013: the file name of these calls needs the target framework
        Report(context, generated.SelectMany(static (input, _) => input.Left
            .Where(c => input.Right.AttributeVariants(c).TargetFramework == true && input.Right.TargetFramework.Length == 0)
            .Select(static c => new DiagnosticInfo(Diagnostics.MissingTargetFramework, c.Source, c.EntryName))));

        // One generated file per source file: an edit changes the interceptable locations of every
        // call in its file, so only that file's interceptors are emitted again
        IncrementalValuesProvider<InterceptorFile> files = generated
            .SelectMany(static (input, _) => input.Left
                .GroupBy(static c => c.FilePath, System.StringComparer.Ordinal)
                .OrderBy(static g => g.Key, System.StringComparer.Ordinal)
                .Select(g => new InterceptorFile(g.Key, g.ToImmutableEquatableArray(), input.Right)))
            .WithTrackingName("InterceptorFiles");

        context.RegisterSourceOutput(files, static (spc, file) =>
        {
            spc.AddSource(InterceptorEmitter.HintName(file.FilePath), InterceptorEmitter.Emit(file.Calls, file.Settings));
        });

        // --snapit-track: the call sites have no source positions, so most edits leave this file as it is
        IncrementalValueProvider<CallSiteList> callSites = generated
            .Select(static (input, _) => CallSites.Collect(input.Left, input.Right))
            .WithTrackingName("CallSites");

        context.RegisterSourceOutput(callSites, static (spc, list) =>
        {
            if (list.CallSites.Length > 0)
            {
                spc.AddSource(CallSites.HintName, CallSites.Emit(list));
            }
        });

        // --snapit-accept and --snapit-track: only a project that references the testing platform can compile the hook
        IncrementalValueProvider<bool> hasTestingPlatform = context.CompilationProvider
            .Select(static (compilation, _) => TestingPlatformHook.IsAvailable(compilation));

        context.RegisterSourceOutput(hasTestingPlatform, static (spc, available) =>
        {
            if (available)
            {
                spc.AddSource(TestingPlatformHook.HintName, TestingPlatformHook.Source);
            }
        });

        // SNAP007 needs every call and the directory options together
        Report(context, generated.SelectMany(static (input, _) => NameCollisions
            .Find(input.Left, input.Right)
            .Select(static pair => new DiagnosticInfo(
                Diagnostics.NameCollision,
                pair.Call.Source,
                pair.Other.Source,
                [pair.Call.StaticName!, pair.Other.DisplayLocation, pair.Other.EntryName]))));
    }

    /// <summary>
    /// Reports cached diagnostic data. Only this last step combines with the compilation, to put each
    /// location in its syntax tree so <c>#pragma warning disable</c> applies; it reruns on every edit
    /// but only looks up trees.
    /// </summary>
    private static void Report(IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<DiagnosticInfo> diagnostics) =>
        context.RegisterSourceOutput(
            diagnostics.Combine(context.CompilationProvider),
            static (spc, pair) => spc.ReportDiagnostic(pair.Left.ToDiagnostic(pair.Right)));
}
