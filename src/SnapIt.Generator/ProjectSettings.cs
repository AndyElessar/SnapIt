using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace SnapIt.Generator;

/// <summary>Project-wide settings shared by all intercepted calls.</summary>
/// <param name="ProjectDirectory">The MSBuild <c>ProjectDir</c>; empty when unknown.</param>
/// <param name="GlobalDirectory"><c>[assembly: SnapItGlobalOptions(Directory = ...)]</c>; null when not set.</param>
internal sealed record ProjectSettings(string ProjectDirectory, string? GlobalDirectory)
{
    public const string GlobalOptionsAttribute = "SnapIt.SnapItGlobalOptionsAttribute";
    public const string ClassOptionsAttribute = "SnapIt.SnapItOptionsAttribute";

    /// <summary>Reads the <c>Directory</c> named argument of the first matching attribute; null when not set.</summary>
    public static string? ReadDirectory(IEnumerable<AttributeData> attributes, string attributeName)
    {
        foreach (AttributeData attribute in attributes)
        {
            if (attribute.AttributeClass?.ToDisplayString() != attributeName)
            {
                continue;
            }

            foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
            {
                if (argument.Key == "Directory"
                    && argument.Value.Kind != TypedConstantKind.Error
                    && argument.Value.Value is string { Length: > 0 } directory)
                {
                    return directory;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Reads every <c>[SnapItOptions]</c> directory that applies to a member, in the order they stack
    /// (design.md §7.2): the outermost type first, the member itself last.
    /// </summary>
    public static List<string> ReadLocalDirectories(ISymbol member)
    {
        List<string> directories = [];
        for (ISymbol? current = member; current is not null and not INamespaceSymbol; current = current.ContainingType)
        {
            string? directory = ReadDirectory(current.GetAttributes(), ClassOptionsAttribute);
            if (directory is not null)
            {
                directories.Insert(0, directory);
            }
        }

        return directories;
    }
}
