using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace SnapIt.Generator;

/// <summary>Project-wide settings shared by all intercepted calls.</summary>
/// <param name="ProjectDirectory">The MSBuild <c>ProjectDir</c>; empty when unknown.</param>
/// <param name="GlobalDirectory"><c>[assembly: SnapItGlobalOptions(Directory = ...)]</c>; null when not set.</param>
/// <param name="TargetFramework">The MSBuild <c>TargetFramework</c>; empty when unknown.</param>
/// <param name="GlobalVariants">The <c>Per...</c> options of <c>[assembly: SnapItGlobalOptions]</c>.</param>
/// <param name="TargetFrameworks">The target frameworks of the project, separated by commas (see <c>build/SnapIt.targets</c>); empty for a project with one target framework.</param>
internal sealed record ProjectSettings(
    string ProjectDirectory, string? GlobalDirectory, string TargetFramework = "", VariantOptions GlobalVariants = default, string TargetFrameworks = "")
{
    /// <summary>
    /// The <c>Per...</c> options that the attributes give a call (design.md §7.4): for each option, the
    /// innermost level that sets it decides.
    /// </summary>
    public VariantOptions AttributeVariants(SnapCall call) => call.LocalVariants.Or(GlobalVariants);

    /// <summary>
    /// The file name parts of a call as far as they are known at compile time, for SNAP007. The names
    /// of the operating system and the architecture are only known at run time, so each is a marker.
    /// </summary>
    public string VariantKey(SnapCall call)
    {
        VariantOptions variants = call.FluentVariants.Or(AttributeVariants(call));
        return (variants.TargetFramework == true ? "." + TargetFramework : "")
            + (variants.OperatingSystem == true ? ".{os}" : "")
            + (variants.Architecture == true ? ".{architecture}" : "");
    }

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
    /// Reads the <c>Per...</c> options of <c>[SnapItOptions]</c>: for each option, the innermost level
    /// that sets it decides (the member first, then each containing type).
    /// </summary>
    public static VariantOptions ReadLocalVariants(ISymbol member)
    {
        VariantOptions variants = default;
        for (ISymbol? current = member; current is not null and not INamespaceSymbol; current = current.ContainingType)
        {
            variants = variants.Or(VariantOptions.Read(current.GetAttributes(), ClassOptionsAttribute));
        }

        return variants;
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

/// <summary>
/// The options that give a snapshot separate files (design.md §7.4). Null means that this level does
/// not set the option.
/// </summary>
internal readonly record struct VariantOptions(bool? TargetFramework, bool? OperatingSystem, bool? Architecture)
{
    /// <summary>Takes each option that this level does not set from the level outside it.</summary>
    public VariantOptions Or(VariantOptions outer) => new(
        TargetFramework ?? outer.TargetFramework,
        OperatingSystem ?? outer.OperatingSystem,
        Architecture ?? outer.Architecture);

    /// <summary>Reads the named arguments of the first matching attribute.</summary>
    public static VariantOptions Read(IEnumerable<AttributeData> attributes, string attributeName)
    {
        foreach (AttributeData attribute in attributes)
        {
            if (attribute.AttributeClass?.ToDisplayString() != attributeName)
            {
                continue;
            }

            VariantOptions variants = default;
            foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
            {
                if (argument.Value.Value is not bool value)
                {
                    continue;
                }

                variants = argument.Key switch
                {
                    "PerTargetFramework" => variants with { TargetFramework = value },
                    "PerOperatingSystem" => variants with { OperatingSystem = value },
                    "PerArchitecture" => variants with { Architecture = value },
                    _ => variants,
                };
            }

            return variants;
        }

        return default;
    }
}
