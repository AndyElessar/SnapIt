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
        var calls = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => SnapCallParser.IsCandidate(node),
                static (ctx, ct) => SnapCallParser.TryParse(ctx, ct))
            .Where(static call => call is not null)
            .Select(static (call, _) => call!)
            .WithTrackingName("SnapCalls");

        context.RegisterSourceOutput(calls.Where(static c => c.UnsupportedFramework.Length > 0), static (spc, call) =>
        {
            Location location = Location.Create(call.FilePath, call.Span, call.LineSpan);
            spc.ReportDiagnostic(Diagnostic.Create(
                Diagnostics.UnsupportedFramework, location, call.UnsupportedFramework, call.UnsupportedRequirement));
        });

        context.RegisterSourceOutput(calls.Where(static c => c.UnsupportedFramework.Length == 0).Collect(), static (spc, calls) =>
        {
            if (!calls.IsEmpty)
            {
                spc.AddSource("SnapIt.Interceptors.g.cs", InterceptorEmitter.Emit(calls));
            }
        });
    }
}
