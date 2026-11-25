using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace SnapIt.Generator;

/// <summary>
/// SNAP005: reports user code that names a type from the <c>SnapIt.Internal</c> namespace.
/// Generated code is skipped, so SnapIt's own interceptors are not reported.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class InternalApiAnalyzer : DiagnosticAnalyzer
{
    private const string InternalNamespace = "SnapIt.Internal";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Diagnostics.InternalApi];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeName, SyntaxKind.IdentifierName, SyntaxKind.GenericName);
    }

    private static void AnalyzeName(SyntaxNodeAnalysisContext context)
    {
        // Only type names are reported: any use of a member (SnapFactory.Create) also names its type,
        // so reporting members as well would report the same use twice
        if (context.SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken).Symbol is INamedTypeSymbol type
            && type.ContainingNamespace?.ToDisplayString() == InternalNamespace)
        {
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.InternalApi, context.Node.GetLocation(), type.Name));
        }
    }
}
