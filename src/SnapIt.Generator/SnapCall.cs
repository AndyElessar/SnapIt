using Microsoft.CodeAnalysis.Text;
using PolyType.Roslyn;

namespace SnapIt.Generator;

/// <summary>
/// A <c>Snap(...)</c> call site. Holds only strings, numbers and value types so it has value equality
/// and can be cached by the incremental pipeline.
/// </summary>
/// <param name="FactoryMethod">The <c>SnapFactory</c> method the interceptor calls.</param>
/// <param name="EntryName">The method that was called (<c>Snap</c>, <c>SnapLines</c>, <c>SnapJson</c> or <c>SnapBinary</c>), for messages.</param>
/// <param name="TypeWithoutToString">For <c>Snap(object)</c>: the argument type when it does not override ToString (SNAP002).</param>
/// <param name="ExceptionType">For <c>Snap($"...")</c>: the type of the first interpolated value that is an exception (SNAP014).</param>
/// <param name="JoinedCollectionType">For <c>Snap(IEnumerable&lt;string&gt;)</c>: the argument type when it is a collection whose elements are joined (SNAP010).</param>
/// <param name="MethodKey">Identifies the enclosing method, to find several calls in one method (SNAP003).</param>
/// <param name="IsTestMethod">Whether the enclosing method is a test method.</param>
/// <param name="HasName">Whether the call chain contains <c>WithName</c>.</param>
/// <param name="HasCaseName">Whether the call chain contains <c>WithCaseName</c>.</param>
/// <param name="HasConstantCaseName">A parameterized test whose last <c>WithCaseName</c> gets a constant (SNAP011).</param>
/// <param name="StaticName">
/// The file name as far as it is known at compile time (argument values written as <c>…</c>), for
/// SNAP007; null when a non-constant <c>WithName</c>/<c>WithCaseName</c> decides it.
/// </param>
/// <param name="NameStart">
/// The start of the file name that is known at compile time, for <c>--snapit-track</c>: the base name,
/// with the case name when it is a constant. Null when a non-constant <c>WithName</c> decides it.
/// </param>
/// <param name="ParametersWithoutToString">SNAP008: test parameters whose type does not override ToString; empty when none.</param>
/// <param name="LocalDirectories">Each <c>[SnapItOptions(Directory = ...)]</c> that applies, from the outermost class to the method; empty when none.</param>
/// <param name="LocalVariants">The <c>Per...</c> options of each <c>[SnapItOptions]</c> that applies; the innermost level that sets an option decides.</param>
/// <param name="FluentVariants">The <c>PerTargetFramework</c>, <c>PerOperatingSystem</c> and <c>PerArchitecture</c> calls of the chain, for SNAP007.</param>
/// <param name="ParameterNames">
/// Comma-separated test method parameter names. An empty entry marks an excluded parameter
/// (for example a CancellationToken). Empty when no argument values are needed.
/// </param>
/// <param name="ArgumentsExpression">C# expression that reads the current test's argument values; empty when not needed.</param>
/// <param name="SuppressedIds">Comma-separated diagnostic IDs to suppress around <paramref name="ArgumentsExpression"/>.</param>
/// <param name="UnsupportedFramework">
/// Set when argument values are needed but the framework API does not exist: the property path and
/// the requirement text for SNAP004. Empty otherwise.
/// </param>
/// <param name="IsDiscarded">Whether the chain's result is thrown away, so it never compares (SNAP009).</param>
/// <param name="HasAsyncLambdaForSyncWriter">Whether an <c>async</c> lambda, a lambda that returns a task, or an <c>async void</c> method is the writer of a synchronous writer overload (SNAP012).</param>
internal sealed record SnapCall(
    int LocationVersion,
    string LocationData,
    string DisplayLocation,
    string ReturnType,
    string FactoryMethod,
    string EntryName,
    string ParameterList,
    string ArgumentList,
    string? TypeWithoutToString,
    string? ExceptionType,
    string? JoinedCollectionType,
    string Directory,
    string ClassName,
    string MethodName,
    string MethodKey,
    bool IsTestMethod,
    bool HasName,
    bool HasCaseName,
    bool HasConstantCaseName,
    string? StaticName,
    string? NameStart,
    ImmutableEquatableArray<ParameterWithoutToString> ParametersWithoutToString,
    ImmutableEquatableArray<string> LocalDirectories,
    VariantOptions LocalVariants,
    VariantOptions FluentVariants,
    string ParameterNames,
    string ArgumentsExpression,
    string SuppressedIds,
    string UnsupportedFramework,
    string UnsupportedRequirement,
    bool IsDiscarded,
    bool HasAsyncLambdaForSyncWriter,
    string FilePath,
    TextSpan Span,
    LinePositionSpan LineSpan)
{
    /// <summary>SNAP001: outside a test method there is no name to use unless <c>WithName</c> gives one.</summary>
    public bool MissingName => !IsTestMethod && !HasName;

    /// <summary>Calls that get an interceptor; calls with a SNAP001/SNAP004 error do not.</summary>
    public bool IsGenerated => !MissingName && UnsupportedFramework.Length == 0;

    /// <summary>A test-method call that keeps the default name (SNAP003 checks these per method).</summary>
    public bool IsUnnamedTestCall => IsTestMethod && !HasName && !HasCaseName;

    /// <summary>Where diagnostics about this call are reported: the <c>Snap</c> name.</summary>
    public SourceSpan Source => new(FilePath, Span, LineSpan);
}

/// <summary>SNAP008: a test parameter whose type does not override ToString.</summary>
internal readonly record struct ParameterWithoutToString(string Name, string Type);

/// <summary>A call to SnapIt's <c>Snap</c> that cannot be resolved while generating code (SNAP006).</summary>
internal sealed record UnresolvedSnap(string MethodName, SourceSpan Source);

/// <summary>What a <c>Snap</c> candidate turned out to be: exactly one of the two is set.</summary>
internal sealed record ParsedSnap(SnapCall? Call, UnresolvedSnap? Unresolved);

/// <summary>The intercepted calls of one source file, emitted as one generated file.</summary>
internal sealed record InterceptorFile(string FilePath, ImmutableEquatableArray<SnapCall> Calls, ProjectSettings Settings);
