using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace SnapIt.Generator;

internal static class SnapCallParser
{
    /// <summary>Cheap syntax-only filter: the invoked name is <c>Snap</c>.</summary>
    public static bool IsCandidate(SyntaxNode node) =>
        node is InvocationExpressionSyntax
        {
            Expression: IdentifierNameSyntax { Identifier.ValueText: "Snap" }
                or MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Snap" }
        };

    public static SnapCall? TryParse(GeneratorSyntaxContext context, CancellationToken ct)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        var model = context.SemanticModel;

        if (model.GetOperation(invocation, ct) is not IInvocationOperation operation)
        {
            return null;
        }

        var target = operation.TargetMethod;
        if (target.Name != "Snap" || target.ContainingType?.ToDisplayString() != "SnapIt.Snapshot")
        {
            return null;
        }

        // Lambdas and local functions are not MethodDeclarationSyntax, so this finds the enclosing test method
        var methodSyntax = invocation.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        if (methodSyntax is null
            || model.GetDeclaredSymbol(methodSyntax, ct) is not { } method
            || TestFramework.Find(method) is not { } framework)
        {
            return null;
        }

        var location = model.GetInterceptableLocation(invocation, ct);
        if (location is null)
        {
            return null;
        }

        var fq = SymbolDisplayFormat.FullyQualifiedFormat;
        var parameterList = string.Join(", ", target.Parameters.Select((p, i) => $"{p.Type.ToDisplayString(fq)} arg{i}"));
        var argumentList = string.Join(", ", target.Parameters.Select((_, i) => $"arg{i}"));

        // Excluded parameters stay as empty entries so names line up with the runtime values by index
        var names = method.Parameters
            .Select(p => p.Type.ToDisplayString() == "System.Threading.CancellationToken" ? "" : p.Name)
            .ToArray();
        bool needsArguments = names.Any(n => n.Length > 0);

        // Generated code reads the argument values straight from the test framework's API
        string[] experimentalIds = [];
        string? argumentsExpression = needsArguments
            ? framework.TryBuildExpression(model.Compilation, out experimentalIds)
            : null;
        bool unsupported = needsArguments && argumentsExpression is null;

        var nameSyntax = invocation.Expression is MemberAccessExpressionSyntax member ? member.Name : invocation.Expression;
        var lineSpan = nameSyntax.GetLocation().GetLineSpan();

        return new SnapCall(
            location.Version,
            location.Data,
            location.GetDisplayLocation(),
            target.ReturnType.ToDisplayString(fq),
            parameterList,
            argumentList,
            GetDirectory(invocation.SyntaxTree.FilePath),
            GetClassName(method.ContainingType),
            method.Name,
            ProjectSettings.ReadClassDirectory(method.ContainingType),
            needsArguments ? string.Join(",", names) : "",
            argumentsExpression ?? "",
            string.Join(",", experimentalIds),
            unsupported ? framework.DisplayPath : "",
            unsupported ? framework.Requirement : "",
            invocation.SyntaxTree.FilePath,
            nameSyntax.Span,
            lineSpan.Span);
    }

    /// <summary>Nested types are joined with '.'; generic types drop their type arguments.</summary>
    private static string GetClassName(INamedTypeSymbol type)
    {
        var name = type.Name;
        for (var outer = type.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            name = outer.Name + "." + name;
        }

        return name;
    }

    private static string GetDirectory(string filePath)
    {
        int index = filePath.LastIndexOfAny(['/', '\\']);
        return index < 0 ? "" : filePath[..index];
    }
}
