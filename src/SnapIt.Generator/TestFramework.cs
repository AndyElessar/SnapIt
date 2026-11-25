using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace SnapIt.Generator;

/// <summary>
/// A supported test framework: how to recognize its test methods and how generated code reads the
/// argument values of the current test.
/// </summary>
/// <param name="TestAttribute">Metadata name of the test method attribute (derived attributes also match).</param>
/// <param name="ContextType">Metadata name of the type that exposes the current test context.</param>
/// <param name="ArgumentsPath">Property path from <paramref name="ContextType"/> to the argument values; the first property is static.</param>
/// <param name="Requirement">Shown in SNAP004 when the path does not exist (no trailing period).</param>
internal sealed record TestFramework(string TestAttribute, string ContextType, string[] ArgumentsPath, string Requirement)
{
    public static readonly TestFramework[] All =
    [
        new("TUnit.Core.TestAttribute",
            "TUnit.Core.TestContext",
            ["Current", "Metadata", "TestDetails", "TestMethodArguments"],
            "Update TUnit to a supported version"),
        new("Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute",
            "Microsoft.VisualStudio.TestTools.UnitTesting.TestContext",
            ["Current", "TestData"],
            "MSTest 4.2 or later is required"),
    ];

    /// <summary>Display form of the path, for diagnostics (for example <c>TestContext.Current.TestData</c>).</summary>
    public string DisplayPath => ContextType.Substring(ContextType.LastIndexOf('.') + 1) + "." + string.Join(".", ArgumentsPath);

    /// <summary>Returns the framework whose test attribute (or a base of it) is applied to the method.</summary>
    public static TestFramework? Find(IMethodSymbol method)
    {
        foreach (AttributeData attribute in method.GetAttributes())
        {
            for (INamedTypeSymbol? type = attribute.AttributeClass; type is not null; type = type.BaseType)
            {
                string name = type.ToDisplayString();
                TestFramework? framework = All.FirstOrDefault(f => f.TestAttribute == name);
                if (framework is not null)
                {
                    return framework;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Builds the C# expression that reads the argument values, or returns null when the path does not
    /// exist in the referenced framework version. Diagnostic IDs of <c>[Experimental]</c> members on the
    /// path are returned so generated code can suppress them.
    /// </summary>
    public string? TryBuildExpression(Compilation compilation, out string[] experimentalIds)
    {
        experimentalIds = [];
        ITypeSymbol? type = compilation.GetTypeByMetadataName(ContextType);
        if (type is null)
        {
            return null;
        }

        List<string> ids = [];
        for (int i = 0; i < ArgumentsPath.Length; i++)
        {
            IPropertySymbol? property = FindProperty(type, ArgumentsPath[i]);
            if (property is null || property.IsStatic != (i == 0))
            {
                return null;
            }

            ids.AddRange(GetExperimentalIds(property));
            type = property.Type;
        }

        experimentalIds = [.. ids.Distinct().OrderBy(id => id, System.StringComparer.Ordinal)];

        // Every step after the static Current is null-conditional
        return "global::" + ContextType + "." + string.Join("?.", ArgumentsPath);
    }

    private static IPropertySymbol? FindProperty(ITypeSymbol type, string name)
    {
        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            IPropertySymbol? property = current.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault();
            if (property is not null)
            {
                return property;
            }
        }

        return null;
    }

    private static IEnumerable<string> GetExperimentalIds(ISymbol symbol) =>
        symbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == "System.Diagnostics.CodeAnalysis.ExperimentalAttribute")
            .Select(a => a.ConstructorArguments.FirstOrDefault().Value as string)
            .OfType<string>();
}
