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
    private const string SnapshotType = "SnapIt.Snapshot";
    /// <summary>Cheap syntax-only filter: the invoked name is <c>Snap</c> or <c>SnapLines</c> (generic or not).</summary>
    public static bool IsCandidate(SyntaxNode node) =>
        node is InvocationExpressionSyntax invocation
        && GetName(invocation.Expression) is "Snap" or "SnapLines";

    private static string? GetName(ExpressionSyntax expression) => expression switch
    {
        SimpleNameSyntax name => name.Identifier.ValueText,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        _ => null,
    };

    public static SnapCall? TryParse(GeneratorSyntaxContext context, CancellationToken ct)
    {
        InvocationExpressionSyntax invocation = (InvocationExpressionSyntax)context.Node;
        SemanticModel model = context.SemanticModel;

        IInvocationOperation? operation = model.GetOperation(invocation, ct) as IInvocationOperation;
        IMethodSymbol? target = operation?.TargetMethod ?? ResolveJsonOverload(invocation, model, ct);
        if (target is null
            || target.Name is not ("Snap" or "SnapLines")
            || target.ContainingType?.ToDisplayString() != SnapshotType)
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

        // Keep '?' on nullable reference types so the interceptor signature matches exactly
        SymbolDisplayFormat fq = SymbolDisplayFormat.FullyQualifiedFormat
            .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);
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
            target.Name == "SnapLines" ? "CreateLines" : "Create",
            parameterList,
            argumentList,
            operation is null ? null : GetTypeWithoutToString(target, operation),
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

    /// <summary>
    /// Resolves <c>Snap(value, jsonTypeInfo)</c> when the call does not bind yet. Generators do not see
    /// each other's output, so <c>MyContext.Default.Type</c> from the System.Text.Json source generator
    /// does not exist while this generator runs. The overload is then picked by its shape, with
    /// <c>T</c> taken from the first argument. In the final compilation the call binds to the same
    /// method, so the interceptor signature matches.
    /// </summary>
    private static IMethodSymbol? ResolveJsonOverload(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken ct)
    {
        if (invocation.ArgumentList.Arguments.Count != 2)
        {
            return null;
        }

        // Ask the method name, not the invocation: the invocation's symbol can be an enclosing
        // conversion (WholeSnap to Task) and the call itself is an invalid operation
        SymbolInfo info = model.GetSymbolInfo(invocation.Expression, ct);
        IEnumerable<IMethodSymbol> methods = info.Symbol is IMethodSymbol resolved
            ? [resolved]
            : info.CandidateSymbols.OfType<IMethodSymbol>();

        IMethodSymbol? json = methods
            .FirstOrDefault(m => m.Name == "Snap"
                && m.ContainingType?.ToDisplayString() == SnapshotType
                && m.TypeParameters.Length == 1
                && m.Parameters.Length == 2);

        ITypeSymbol? valueType = model.GetTypeInfo(invocation.ArgumentList.Arguments[0].Expression, ct).Type;
        if (json is null || valueType is null || valueType.TypeKind == TypeKind.Error)
        {
            return null;
        }

        return json.OriginalDefinition.Construct(valueType);
    }

    /// <summary>
    /// For <c>Snap(object)</c>: the display name of the argument's type when it does not override
    /// <c>ToString()</c> (SNAP002); null otherwise, or when the type is not known at compile time.
    /// </summary>
    private static string? GetTypeWithoutToString(IMethodSymbol target, IInvocationOperation operation)
    {
        if (target.Parameters.Length != 1
            || target.Parameters[0].Type.SpecialType != SpecialType.System_Object
            || operation.Arguments.Length != 1)
        {
            return null;
        }

        // The argument is implicitly boxed or converted to object; the static type before that is what
        // matters. An explicit cast written by the user is kept: (object)x means "type unknown".
        IOperation argument = operation.Arguments[0].Value;
        while (argument is IConversionOperation { IsImplicit: true } conversion)
        {
            argument = conversion.Operand;
        }

        ITypeSymbol? type = argument.Type;
        if (type is null
            || type.IsAnonymousType   // Compiler-generated ToString, not visible through GetMembers
            || type.SpecialType == SpecialType.System_Object
            || type.TypeKind is TypeKind.Interface or TypeKind.TypeParameter or TypeKind.Dynamic or TypeKind.Error)
        {
            return null;
        }

        for (ITypeSymbol? current = type;
             current is not null && current.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType);
             current = current.BaseType)
        {
            if (current.GetMembers("ToString").OfType<IMethodSymbol>().Any(m => m.IsOverride && m.Parameters.Length == 0))
            {
                return null;
            }
        }

        return type.ToDisplayString();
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
