using Microsoft.CodeAnalysis.Text;

namespace SnapIt.Generator;

/// <summary>
/// An intercepted <c>Snap(...)</c> call site. Holds only strings, numbers and value types so it has
/// value equality and can be cached by the incremental pipeline.
/// </summary>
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
    string ParameterList,
    string ArgumentList,
    string Directory,
    string ClassName,
    string MethodName,
    string? ClassDirectory,
    string ParameterNames,
    string ArgumentsExpression,
    string SuppressedIds,
    string UnsupportedFramework,
    string UnsupportedRequirement,
    string FilePath,
    TextSpan Span,
    LinePositionSpan LineSpan);
