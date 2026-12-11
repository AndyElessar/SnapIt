using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace SnapIt.Generator;

/// <summary>Project-wide settings shared by all intercepted calls.</summary>
/// <param name="ProjectDirectory">The MSBuild <c>ProjectDir</c>; empty when unknown.</param>
/// <param name="GlobalDirectory"><c>[assembly: SnapItGlobalOptions(Directory = ...)]</c>; null when not set.</param>
/// <param name="TargetFramework">The MSBuild <c>TargetFramework</c>; empty when unknown.</param>
/// <param name="GlobalPerTargetFramework"><c>[assembly: SnapItGlobalOptions(PerTargetFramework = ...)]</c>; false when not set.</param>
internal sealed record ProjectSettings(
    string ProjectDirectory, string? GlobalDirectory, string TargetFramework = "", bool GlobalPerTargetFramework = false)
{
    /// <summary>
    /// Whether the call has one snapshot file for each target framework (design.md §7.4): the innermost
    /// level that sets the option decides.
    /// </summary>
    public bool IsPerTargetFramework(SnapCall call) => call.PerTargetFramework ?? GlobalPerTargetFramework;

    /// <summary>The part that <see cref="IsPerTargetFramework"/> adds to the file name; empty when none.</summary>
    public string TargetFrameworkPart(SnapCall call) =>
        IsPerTargetFramework(call) && TargetFramework.Length > 0 ? "." + TargetFramework : "";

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

    /// <summary>Reads the <c>PerTargetFramework</c> named argument of the first matching attribute; null when not set.</summary>
    public static bool? ReadPerTargetFramework(IEnumerable<AttributeData> attributes, string attributeName)
    {
        foreach (AttributeData attribute in attributes)
        {
            if (attribute.AttributeClass?.ToDisplayString() != attributeName)
            {
                continue;
            }

            foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
            {
                if (argument.Key == "PerTargetFramework" && argument.Value.Value is bool value)
                {
                    return value;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Reads <c>[SnapItOptions(PerTargetFramework = ...)]</c> from the innermost level that sets it:
    /// the member first, then each containing type. Null when no level sets it.
    /// </summary>
    public static bool? ReadLocalPerTargetFramework(ISymbol member)
    {
        for (ISymbol? current = member; current is not null and not INamespaceSymbol; current = current.ContainingType)
        {
            if (ReadPerTargetFramework(current.GetAttributes(), ClassOptionsAttribute) is { } value)
            {
                return value;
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
