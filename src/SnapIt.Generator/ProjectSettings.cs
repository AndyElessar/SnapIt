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

    /// <summary>Reads <c>[SnapItOptions]</c> from the type or, for nested types, the nearest outer type that has it.</summary>
    public static string? ReadClassDirectory(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
        {
            string? directory = ReadDirectory(current.GetAttributes(), ClassOptionsAttribute);
            if (directory is not null)
            {
                return directory;
            }
        }

        return null;
    }
}
