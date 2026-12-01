using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using PolyType.Roslyn;

namespace SnapIt.Generator;

/// <summary>A place in a source file, kept as plain values so it can be cached.</summary>
internal readonly record struct SourceSpan(string FilePath, TextSpan Span, LinePositionSpan LineSpan)
{
    /// <summary>
    /// A location in the compilation's syntax tree, so <c>#pragma warning disable</c> and per-file
    /// .editorconfig severities apply. Falls back to a file location when the tree is gone.
    /// </summary>
    public Location ToLocation(Compilation compilation)
    {
        foreach (SyntaxTree tree in compilation.SyntaxTrees)
        {
            if (tree.FilePath == FilePath)
            {
                return Location.Create(tree, Span);
            }
        }

        return Location.Create(FilePath, Span, LineSpan);
    }
}

/// <summary>
/// A diagnostic as cacheable data. The <see cref="Diagnostic"/> is created only at the output edge,
/// where the compilation gives the syntax tree for its location.
/// </summary>
internal sealed record DiagnosticInfo(
    DiagnosticDescriptor Descriptor,
    SourceSpan Location,
    SourceSpan? AdditionalLocation,
    ImmutableEquatableArray<string> Arguments)
{
    public DiagnosticInfo(DiagnosticDescriptor descriptor, SourceSpan location, params string[] arguments)
        : this(descriptor, location, null, [.. arguments])
    {
    }

    public Diagnostic ToDiagnostic(Compilation compilation) => Diagnostic.Create(
        Descriptor,
        Location.ToLocation(compilation),
        AdditionalLocation is { } additional ? new[] { additional.ToLocation(compilation) } : null,
        [.. Arguments]);
}
