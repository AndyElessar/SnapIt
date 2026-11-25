using Microsoft.CodeAnalysis;

namespace SnapIt.Generator;

internal static class Diagnostics
{
    /// <summary>{0}: property path, {1}: requirement text.</summary>
    public static readonly DiagnosticDescriptor UnsupportedFramework = new(
        id: "SNAP004",
        title: "Test framework version is not supported",
        messageFormat: "Snapshot names of parameterized tests need the argument values at run time, but '{0}' was not found. {1}.",
        category: "SnapIt",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);
}
