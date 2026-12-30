using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using PolyType.Roslyn;

namespace SnapIt.Generator;

internal static class SnapCallParser
{
    private const string SnapshotType = "SnapIt.Snapshot";
    /// <summary>Cheap syntax-only filter: the invoked name is one of the entry points (generic or not).</summary>
    public static bool IsCandidate(SyntaxNode node) =>
        node is InvocationExpressionSyntax invocation
        && GetName(invocation.Expression) is "Snap" or "SnapLines" or "SnapJson" or "SnapBinary";

    private static string? GetName(ExpressionSyntax expression) => expression switch
    {
        SimpleNameSyntax name => name.Identifier.ValueText,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        _ => null,
    };

    /// <summary>
    /// Parses a candidate once: an interceptable call, a SnapIt call that cannot be resolved (SNAP006),
    /// or null for every other call.
    /// </summary>
    public static ParsedSnap? Parse(GeneratorSyntaxContext context, CancellationToken ct)
    {
        InvocationExpressionSyntax invocation = (InvocationExpressionSyntax)context.Node;
        SemanticModel model = context.SemanticModel;

        IInvocationOperation? operation = model.GetOperation(invocation, ct) as IInvocationOperation;
        IMethodSymbol? target = operation?.TargetMethod ?? ResolveGenericOverload(invocation, model, ct);
        if (target is null)
        {
            UnresolvedSnap? unresolved = FindUnresolved(invocation, model, ct);
            return unresolved is null ? null : new ParsedSnap(null, unresolved);
        }

        SnapCall? call = TryParse(invocation, model, operation, target, ct);
        return call is null ? null : new ParsedSnap(call, null);
    }

    private static SnapCall? TryParse(
        InvocationExpressionSyntax invocation, SemanticModel model, IInvocationOperation? operation, IMethodSymbol target, CancellationToken ct)
    {
        if (target.Name is not ("Snap" or "SnapLines" or "SnapJson" or "SnapBinary")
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
        Chain chain = GetChain(invocation, model, ct);

        // Keep '?' on nullable reference types so the interceptor signature matches exactly
        SymbolDisplayFormat fq = SymbolDisplayFormat.FullyQualifiedFormat
            .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);
        // ref/in/out are part of the signature (for example the interpolated string handler, design.md §5.3)
        string parameterList = string.Join(", ", target.Parameters.Select((p, i) => $"{RefPrefix(p)}{p.Type.ToDisplayString(fq)} arg{i}"));
        string argumentList = string.Join(", ", target.Parameters.Select((p, i) => $"{RefPrefix(p)}arg{i}"));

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

        bool hasName = chain.Names.Contains("WithName");
        bool hasCaseName = chain.Names.Contains("WithCaseName");
        string className = GetClassName(containingType);

        // SNAP011: every case of a parameterized test would get the same constant case name
        bool hasConstantCaseName = needsArguments && hasCaseName && chain.CaseName is not null;

        // SNAP008: values of these parameters would all format as their type name
        ImmutableEquatableArray<ParameterWithoutToString> parametersWithoutToString = needsArguments && !hasCaseName
            ? [.. method!.Parameters
                .Where(p => names.Contains(p.Name) && LacksToString(NamedType(p.Type)))
                .Select(p => new ParameterWithoutToString(p.Name, NamedType(p.Type).ToDisplayString()))]
            : [];

        ExpressionSyntax nameSyntax = GetNameSyntax(invocation);
        FileLinePositionSpan lineSpan = nameSyntax.GetLocation().GetLineSpan();

        return new SnapCall(
            location.Version,
            location.Data,
            location.GetDisplayLocation(),
            target.ReturnType.ToDisplayString(fq),
            target.Name switch
            {
                "SnapLines" => "CreateLines",
                "SnapJson" => "CreateJson",
                "SnapBinary" => "CreateBinary",
                _ => "Create",
            },
            target.Name,
            parameterList,
            argumentList,
            operation is null ? null : GetTypeWithoutToString(target, operation),
            GetInterpolatedExceptionType(invocation, model, target, ct),
            operation is null ? null : GetJoinedCollectionType(target, operation),
            GetDirectory(invocation.SyntaxTree.FilePath),
            className,
            member.Name,
            member.ToDisplayString(),
            framework is not null,
            hasName,
            hasCaseName,
            hasConstantCaseName,
            BuildStaticName(chain, className + "." + member.Name, needsArguments ? names : []),
            BuildNameStart(chain, className + "." + member.Name),
            parametersWithoutToString,
            [.. ProjectSettings.ReadLocalDirectories(member)],
            ProjectSettings.ReadLocalVariants(member),
            chain.Variants,
            needsArguments ? string.Join(",", names) : "",
            argumentsExpression ?? "",
            string.Join(",", experimentalIds),
            unsupported ? framework!.DisplayPath : "",
            unsupported ? framework!.Requirement : "",
            IsDiscarded(chain.Outermost, model, ct),
            IsAsyncCodeForSyncWriter(invocation, model, operation, target, ct),
            invocation.SyntaxTree.FilePath,
            nameSyntax.Span,
            lineSpan.Span);
    }

    private static string RefPrefix(IParameterSymbol parameter) => parameter.RefKind switch
    {
        RefKind.Ref => "ref ",
        RefKind.In => "in ",
        RefKind.Out => "out ",
        _ => "",
    };

    /// <summary>
    /// Resolves <c>SnapJson(value, jsonTypeInfo)</c>, <c>Snap(value, writer)</c> or
    /// <c>SnapBinary(value, writer)</c> when the call does not bind yet. Generators do not see each other's output, so <c>MyContext.Default.Type</c> from the
    /// System.Text.Json source generator (or code that a writer lambda calls) does not exist while this
    /// generator runs. Each of the three names has one generic overload, and <c>T</c> is taken from
    /// the first argument (design.md §5). In the final compilation the call binds to the same method,
    /// so the interceptor signature matches.
    /// </summary>
    private static IMethodSymbol? ResolveGenericOverload(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken ct)
    {
        // Two arguments, or three with the options of SnapJson
        int count = invocation.ArgumentList.Arguments.Count;
        if (count is not (2 or 3))
        {
            return null;
        }

        // Ask the method name, not the invocation: the invocation's symbol can be an enclosing
        // conversion (WholeSnap to Task) and the call itself is an invalid operation
        SymbolInfo info = model.GetSymbolInfo(invocation.Expression, ct);
        IEnumerable<IMethodSymbol> methods = info.Symbol is IMethodSymbol resolved
            ? [resolved]
            : info.CandidateSymbols.OfType<IMethodSymbol>();

        ITypeSymbol? valueType = model.GetTypeInfo(invocation.ArgumentList.Arguments[0].Expression, ct).Type;
        if (valueType is null || valueType.TypeKind == TypeKind.Error)
        {
            return null;
        }

        IMethodSymbol[] generic = [.. methods
            .Where(m => m.ContainingType?.ToDisplayString() == SnapshotType
                && m.TypeParameters.Length == 1
                && m.Parameters.Length >= count)];

        // Snap and SnapBinary have a synchronous and an asynchronous writer overload. Their delegates
        // have 2 and 3 parameters, so the parameters of the lambda say which one is meant. Any other
        // writer expression cannot be told apart here and becomes SNAP006.
        if (generic.Length > 1)
        {
            int? lambdaParameters = LambdaParameterCount(invocation.ArgumentList.Arguments[1].Expression);
            generic = [.. generic.Where(m =>
                m.Parameters[1].Type is INamedTypeSymbol { DelegateInvokeMethod: { } invoke }
                && invoke.Parameters.Length == lambdaParameters)];
        }

        return generic.Length == 1 ? generic[0].OriginalDefinition.Construct(valueType) : null;
    }

    /// <summary>The number of parameters of a lambda or anonymous method; null for any other expression.</summary>
    private static int? LambdaParameterCount(ExpressionSyntax expression) => expression switch
    {
        ParenthesizedLambdaExpressionSyntax lambda => lambda.ParameterList.Parameters.Count,
        SimpleLambdaExpressionSyntax => 1,
        AnonymousMethodExpressionSyntax { ParameterList: { } parameters } => parameters.Parameters.Count,
        _ => null,
    };

    /// <summary>
    /// SNAP012: an <c>async</c> lambda or an <c>async void</c> method as the writer of the synchronous
    /// <c>Snap(value, writer)</c> or <c>SnapBinary(value, writer)</c>. It runs as <c>async void</c>
    /// there, so the snapshot would compare before it has finished writing. The same holds for a
    /// lambda whose expression body is a task, such as <c>(w, v) => WriteAsync(w, v)</c>: the task is
    /// thrown away.
    /// </summary>
    private static bool IsAsyncCodeForSyncWriter(
        InvocationExpressionSyntax invocation, SemanticModel model, IInvocationOperation? operation, IMethodSymbol target, CancellationToken ct)
    {
        if (target.Parameters.Length != 2
            || target.Parameters[1].Type.Name is not ("SnapWriter" or "SnapBinaryWriter")
            || invocation.ArgumentList.Arguments.Count != 2)
        {
            return false;
        }

        // A lambda: its syntax is enough, so this also works when the call does not bind yet
        if (invocation.ArgumentList.Arguments[1].Expression is AnonymousFunctionExpressionSyntax function)
        {
            return function.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword)
                || (function.ExpressionBody is { } body && IsTask(model.GetTypeInfo(body, ct).Type));
        }

        // A method passed by name. Only a method in source says that it is async.
        return operation is { Arguments.Length: 2 }
            && operation.Arguments[1].Value is IDelegateCreationOperation { Target: IMethodReferenceOperation { Method: { IsAsync: true, ReturnsVoid: true } } };
    }

    /// <summary>Task, ValueTask and their generic forms.</summary>
    private static bool IsTask(ITypeSymbol? type) =>
        type is { Name: "Task" or "ValueTask" }
        && type.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";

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

        return StaticArgumentType(operation) is { } type && LacksToString(type) ? DisplayName(type) : null;
    }

    /// <summary>
    /// SNAP014, for <c>Snap($"...")</c>: the display name of the first interpolated value whose
    /// static type is an exception. Its text would be <c>ToString()</c> with the stack trace, because
    /// only an exception that is the argument itself binds to <c>Snap(Exception)</c>. Null when
    /// there is none, also for an explicit <c>{e.ToString()}</c> or <c>{(object)e}</c>.
    /// </summary>
    private static string? GetInterpolatedExceptionType(
        InvocationExpressionSyntax invocation, SemanticModel model, IMethodSymbol target, CancellationToken ct)
    {
        if (target.Parameters.Length != 1
            || target.Parameters[0].Type.Name != "InvariantInterpolatedStringHandler"
            || invocation.ArgumentList.Arguments.Count != 1)
        {
            return null;
        }

        ExpressionSyntax argument = invocation.ArgumentList.Arguments[0].Expression;
        while (argument is ParenthesizedExpressionSyntax parenthesized)
        {
            argument = parenthesized.Expression;
        }

        if (argument is not InterpolatedStringExpressionSyntax interpolated)
        {
            return null;
        }

        foreach (InterpolationSyntax interpolation in interpolated.Contents.OfType<InterpolationSyntax>())
        {
            if (model.GetTypeInfo(interpolation.Expression, ct).Type is { } type && IsException(type))
            {
                return DisplayName(type);
            }
        }

        return null;
    }

    /// <summary>The type name for a message, without the '?' of a nullable reference type.</summary>
    private static string DisplayName(ITypeSymbol type) =>
        type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString();

    /// <summary>
    /// The type is <c>System.Exception</c> or derives from it, so its text has the stack trace when
    /// the exception was thrown. A type parameter counts when a constraint says so.
    /// </summary>
    private static bool IsException(ITypeSymbol type)
    {
        if (type is ITypeParameterSymbol parameter)
        {
            return parameter.ConstraintTypes.Any(IsException);
        }

        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (current is INamedTypeSymbol
                {
                    Name: "Exception",
                    Arity: 0,
                    ContainingType: null,
                    ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
                })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// For <c>Snap(IEnumerable&lt;string&gt;)</c>: the display name of the argument's type when it is a
    /// collection such as <c>string[]</c> or <c>List&lt;string&gt;</c>, whose elements are usually lines
    /// (SNAP010). Null when the static type is exactly <c>IEnumerable&lt;string&gt;</c>, as for token streams.
    /// The lines of a file are reported too, also for <c>Snap(IAsyncEnumerable&lt;string&gt;)</c>:
    /// <c>File.ReadLines</c> and <c>File.ReadLinesAsync</c> have that exact type.
    /// </summary>
    private static string? GetJoinedCollectionType(IMethodSymbol target, IInvocationOperation operation)
    {
        if (target.Name != "Snap" || target.Parameters.Length != 1 || operation.Arguments.Length != 1)
        {
            return null;
        }

        ITypeSymbol parameter = target.Parameters[0].Type;
        bool synchronous = IsEnumerableOfString(parameter);
        if (!synchronous && !IsAsyncEnumerableOfString(parameter))
        {
            return null;
        }

        IOperation argument = ArgumentBeforeImplicitConversions(operation);
        if (argument is IInvocationOperation { TargetMethod: { Name: "ReadLines" or "ReadLinesAsync" } method }
            && method.ContainingType?.ToDisplayString() == "System.IO.File")
        {
            return $"File.{method.Name}(...)";
        }

        return synchronous && argument.Type is { } type && !IsEnumerableOfString(type) ? type.ToDisplayString() : null;
    }

    private static bool IsEnumerableOfString(ITypeSymbol type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Collections_Generic_IEnumerable_T } named
        && named.TypeArguments[0].SpecialType == SpecialType.System_String;

    private static bool IsAsyncEnumerableOfString(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "IAsyncEnumerable", TypeArguments: [{ SpecialType: SpecialType.System_String }] } named
        && named.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic";

    /// <summary>
    /// The static type of the only argument before implicit conversions (boxing, or the conversion to
    /// the parameter type). An explicit cast written by the user is kept: <c>(object)x</c> means "type
    /// unknown", and <c>(IEnumerable&lt;string&gt;)lines</c> means "join on purpose".
    /// </summary>
    private static ITypeSymbol? StaticArgumentType(IInvocationOperation operation) =>
        ArgumentBeforeImplicitConversions(operation).Type;

    private static IOperation ArgumentBeforeImplicitConversions(IInvocationOperation operation)
    {
        IOperation argument = operation.Arguments[0].Value;
        while (argument is IConversionOperation { IsImplicit: true } conversion)
        {
            argument = conversion.Operand;
        }

        return argument;
    }

    /// <summary>
    /// True when the type is known not to override <c>ToString()</c>, so its text is only the type
    /// name. False when it overrides it, or when the runtime type is not known at compile time.
    /// </summary>
    private static bool LacksToString(ITypeSymbol type)
    {
        if (type.IsAnonymousType   // Compiler-generated ToString, not visible through GetMembers
            || type.SpecialType == SpecialType.System_Object
            || type.TypeKind is TypeKind.Interface or TypeKind.TypeParameter or TypeKind.Dynamic or TypeKind.Error)
        {
            return false;
        }

        for (ITypeSymbol? current = type;
             current is not null && current.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType);
             current = current.BaseType)
        {
            if (current.GetMembers("ToString").OfType<IMethodSymbol>().Any(m => m.IsOverride && m.Parameters.Length == 0))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The type whose text appears in the file name: collections are written element by element, so
    /// their element type counts (design.md §7.1).
    /// </summary>
    private static ITypeSymbol NamedType(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol array)
        {
            return array.ElementType;
        }

        if (type.SpecialType == SpecialType.System_String)
        {
            return type;
        }

        INamedTypeSymbol? enumerable = type.AllInterfaces
            .FirstOrDefault(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T);
        return enumerable?.TypeArguments[0] ?? type;
    }

    /// <summary>The methods chained after the call, e.g. <c>Snap(x).Split().WithName("a")</c>.</summary>
    private sealed class Chain
    {
        public HashSet<string> Names { get; } = [];

        /// <summary>Argument of the last <c>WithName</c>; null when it is not a constant.</summary>
        public string? Name { get; set; }

        /// <summary>Argument of the last <c>WithCaseName</c>; null when it is not a constant.</summary>
        public string? CaseName { get; set; }

        /// <summary>The <c>Per...</c> calls of the chain (design.md §7.4); the last call of each kind decides.</summary>
        public VariantOptions Variants { get; set; }

        /// <summary>A <c>Per...</c> call gets a value that is not a constant, so the file name is only known at run time.</summary>
        public bool HasUnknownVariant { get; set; }

        /// <summary>The last call of the chain, whose result is what the test uses.</summary>
        public ExpressionSyntax Outermost { get; set; } = null!;
    }

    private static Chain GetChain(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken ct)
    {
        Chain chain = new();
        ExpressionSyntax current = invocation;
        while (current.Parent is MemberAccessExpressionSyntax access
               && access.Expression == current
               && access.Parent is InvocationExpressionSyntax next)
        {
            string name = access.Name.Identifier.ValueText;
            chain.Names.Add(name);

            string? constant = next.ArgumentList.Arguments.Count == 1
                && model.GetConstantValue(next.ArgumentList.Arguments[0].Expression, ct) is { HasValue: true, Value: string text }
                ? text
                : null;
            if (name == "WithName")
            {
                chain.Name = constant;
            }
            else if (name == "WithCaseName")
            {
                chain.CaseName = constant;
            }

            if (name is "PerTargetFramework" or "PerOperatingSystem" or "PerArchitecture")
            {
                // No argument means true
                bool? enabled = next.ArgumentList.Arguments.Count == 0
                    ? true
                    : model.GetConstantValue(next.ArgumentList.Arguments[0].Expression, ct) is { HasValue: true, Value: bool value } ? value : null;
                chain.HasUnknownVariant |= enabled is null;
                chain.Variants = name switch
                {
                    "PerTargetFramework" => chain.Variants with { TargetFramework = enabled },
                    "PerOperatingSystem" => chain.Variants with { OperatingSystem = enabled },
                    _ => chain.Variants with { Architecture = enabled },
                };
            }

            current = next;
        }

        chain.Outermost = current;
        return chain;
    }

    /// <summary>
    /// SNAP009: the chain's result is thrown away, so it is never converted to Task and never compares.
    /// Covers expression statements (also the implicit one of a void expression body) and discards.
    /// </summary>
    private static bool IsDiscarded(ExpressionSyntax outermost, SemanticModel model, CancellationToken ct)
    {
        IOperation? operation = model.GetOperation(outermost, ct);
        if (operation is null)
        {
            return outermost.Parent is ExpressionStatementSyntax;
        }

        return operation.Parent is IExpressionStatementOperation
            or ISimpleAssignmentOperation { Target: IDiscardOperation };
    }

    /// <summary>
    /// The snapshot file name as far as it is known at compile time, for SNAP007. Argument values are
    /// written as <c>…</c>. Null when <c>WithName</c>/<c>WithCaseName</c> or a <c>Per...</c> call
    /// get a non-constant value, so the name is only known at run time.
    /// </summary>
    private static string? BuildStaticName(Chain chain, string defaultBaseName, string[] parameterNames)
    {
        string? baseName = chain.Names.Contains("WithName")
            ? chain.Name is null ? null : Sanitize(chain.Name)
            : defaultBaseName;

        string? suffix = chain.Names.Contains("WithCaseName")
            ? chain.CaseName is null ? null : chain.CaseName.Length == 0 ? "" : "@" + Sanitize(chain.CaseName)
            : string.Concat(parameterNames.Where(n => n.Length > 0).Select(n => "@" + n + "=…"));

        return baseName is null || suffix is null || chain.HasUnknownVariant ? null : baseName + suffix;
    }

    /// <summary>
    /// The start of the snapshot file name that is known at compile time, for the call sites of
    /// <c>--snapit-track</c> (design.md §8). Argument values, a case name that is not a constant and
    /// the <c>Per...</c> parts come after it. Null when <c>WithName</c> gets a non-constant value.
    /// </summary>
    private static string? BuildNameStart(Chain chain, string defaultBaseName)
    {
        string? baseName = chain.Names.Contains("WithName")
            ? chain.Name is null ? null : Sanitize(chain.Name)
            : defaultBaseName;

        return baseName is not null && chain.Names.Contains("WithCaseName") && chain.CaseName is { Length: > 0 } caseName
            ? baseName + "@" + Sanitize(caseName)
            : baseName;
    }

    /// <summary>Same as the runtime <c>SnapshotNaming.SanitizeName</c>.</summary>
    private static string Sanitize(string name) =>
        new(name.Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or '+' or '=' ? c : '_').ToArray());

    private static ExpressionSyntax GetNameSyntax(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax access ? access.Name : invocation.Expression;

    /// <summary>
    /// SNAP006: a call to SnapIt's <c>Snap</c> that cannot be resolved while generating code, so it
    /// would not be intercepted. Returns null for every other call.
    /// </summary>
    private static UnresolvedSnap? FindUnresolved(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken ct)
    {
        SymbolInfo info = model.GetSymbolInfo(invocation.Expression, ct);
        bool isSnapIt = info.CandidateSymbols
            .OfType<IMethodSymbol>()
            .Any(m => m.ContainingType?.ToDisplayString() == SnapshotType);
        if (!isSnapIt)
        {
            return null;
        }

        ExpressionSyntax nameSyntax = GetNameSyntax(invocation);
        FileLinePositionSpan lineSpan = nameSyntax.GetLocation().GetLineSpan();
        return new UnresolvedSnap(GetName(invocation.Expression)!, new SourceSpan(invocation.SyntaxTree.FilePath, nameSyntax.Span, lineSpan.Span));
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
