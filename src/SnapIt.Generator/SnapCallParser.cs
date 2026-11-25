using System.Collections.Generic;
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
        InvocationExpressionSyntax invocation = (InvocationExpressionSyntax)context.Node;
        SemanticModel model = context.SemanticModel;

        if (model.GetOperation(invocation, ct) is not IInvocationOperation operation)
        {
            return null;
        }

        IMethodSymbol target = operation.TargetMethod;
        if (target.Name != "Snap" || target.ContainingType?.ToDisplayString() != "SnapIt.Snapshot")
        {
            return null;
        }

        // Lambdas and local functions belong to the member that contains them
        ISymbol? member = model.GetEnclosingSymbol(invocation.SpanStart, ct);
        while (member is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
        {
            member = member.ContainingSymbol;
        }

        if (member?.ContainingType is not { } containingType)
        {
            return null;
        }

        InterceptableLocation? location = model.GetInterceptableLocation(invocation, ct);
        if (location is null)
        {
            return null;
        }

        IMethodSymbol? method = member as IMethodSymbol;
        TestFramework? framework = method is null ? null : TestFramework.Find(method);
        HashSet<string> chain = GetChainMethodNames(invocation);

        SymbolDisplayFormat fq = SymbolDisplayFormat.FullyQualifiedFormat;
        string parameterList = string.Join(", ", target.Parameters.Select((p, i) => $"{p.Type.ToDisplayString(fq)} arg{i}"));
        string argumentList = string.Join(", ", target.Parameters.Select((_, i) => $"arg{i}"));

        // Only test methods have arguments to put into the name. Excluded parameters stay as empty
        // entries so names line up with the runtime values by index.
        string[] names = framework is null || method is null
            ? []
            : [.. method.Parameters.Select(p => p.Type.ToDisplayString() == "System.Threading.CancellationToken" ? "" : p.Name)];
        bool needsArguments = names.Any(n => n.Length > 0);

        // Generated code reads the argument values straight from the test framework's API
        string[] experimentalIds = [];
        string? argumentsExpression = needsArguments
            ? framework!.TryBuildExpression(model.Compilation, out experimentalIds)
            : null;
        bool unsupported = needsArguments && argumentsExpression is null;

        ExpressionSyntax nameSyntax = invocation.Expression is MemberAccessExpressionSyntax access ? access.Name : invocation.Expression;
        FileLinePositionSpan lineSpan = nameSyntax.GetLocation().GetLineSpan();

        return new SnapCall(
            location.Version,
            location.Data,
            location.GetDisplayLocation(),
            target.ReturnType.ToDisplayString(fq),
            parameterList,
            argumentList,
            GetDirectory(invocation.SyntaxTree.FilePath),
            GetClassName(containingType),
            member.Name,
            member.ToDisplayString(),
            framework is not null,
            chain.Contains("WithFileName"),
            chain.Contains("WithParameterName"),
            ProjectSettings.ReadClassDirectory(containingType),
            needsArguments ? string.Join(",", names) : "",
            argumentsExpression ?? "",
            string.Join(",", experimentalIds),
            unsupported ? framework!.DisplayPath : "",
            unsupported ? framework!.Requirement : "",
            invocation.SyntaxTree.FilePath,
            nameSyntax.Span,
            lineSpan.Span);
    }

    /// <summary>Names of the methods chained after the call, e.g. <c>Snap(x).Split().WithFileName("a")</c>.</summary>
    private static HashSet<string> GetChainMethodNames(InvocationExpressionSyntax invocation)
    {
        HashSet<string> names = [];
        ExpressionSyntax current = invocation;
        while (current.Parent is MemberAccessExpressionSyntax access
               && access.Expression == current
               && access.Parent is InvocationExpressionSyntax next)
        {
            names.Add(access.Name.Identifier.ValueText);
            current = next;
        }

        return names;
    }

    /// <summary>Nested types are joined with '.'; generic types drop their type arguments.</summary>
    private static string GetClassName(INamedTypeSymbol type)
    {
        string name = type.Name;
        for (INamedTypeSymbol? outer = type.ContainingType; outer is not null; outer = outer.ContainingType)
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
