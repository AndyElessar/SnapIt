using Microsoft.CodeAnalysis.Text;

namespace SnapIt.Generator;

/// <summary>
/// A <c>Snap(...)</c> call site. Holds only strings, numbers and value types so it has value equality
/// and can be cached by the incremental pipeline.
/// </summary>
/// <param name="FactoryMethod">The <c>SnapFactory</c> method the interceptor calls.</param>
/// <param name="TypeWithoutToString">For <c>Snap(object)</c>: the argument type when it does not override ToString (SNAP002).</param>
/// <param name="MethodKey">Identifies the enclosing method, to find several calls in one method (SNAP003).</param>
/// <param name="IsTestMethod">Whether the enclosing method is a test method.</param>
/// <param name="HasFileName">Whether the call chain contains <c>WithFileName</c>.</param>
/// <param name="HasParameterName">Whether the call chain contains <c>WithParameterName</c>.</param>
/// <param name="ClassDirectory"><c>[SnapItOptions(Directory = ...)]</c> of the test class; null when not set.</param>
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
internal sealed record SnapCall(
    int LocationVersion,
    string LocationData,
    string DisplayLocation,
    string ReturnType,
    string FactoryMethod,
    string ParameterList,
    string ArgumentList,
    string? TypeWithoutToString,
    string Directory,
    string ClassName,
    string MethodName,
    string MethodKey,
    bool IsTestMethod,
    bool HasFileName,
    bool HasParameterName,
    string? ClassDirectory,
    string ParameterNames,
    string ArgumentsExpression,
    string SuppressedIds,
    string UnsupportedFramework,
    string UnsupportedRequirement,
    string FilePath,
    TextSpan Span,
    LinePositionSpan LineSpan)
{
    /// <summary>SNAP001: outside a test method there is no name to use unless <c>WithFileName</c> gives one.</summary>
    public bool MissingFileName => !IsTestMethod && !HasFileName;

    /// <summary>Calls that get an interceptor; calls with a SNAP001/SNAP004 error do not.</summary>
    public bool IsGenerated => !MissingFileName && UnsupportedFramework.Length == 0;
}
