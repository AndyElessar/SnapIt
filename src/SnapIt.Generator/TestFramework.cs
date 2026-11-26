using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace SnapIt.Generator;

/// <summary>
/// A supported test framework: how to recognize its test methods and how generated code reads the
/// argument values of the current test.
/// </summary>
/// <param name="TestAttributes">
/// Metadata names of test method attributes. An attribute matches when its class, a base class, or one
/// of its interfaces has one of these names.
/// </param>
/// <param name="ContextType">Metadata name of the type that exposes the current test context.</param>
/// <param name="ArgumentsPath">
/// Property path from <paramref name="ContextType"/> to the argument values; the first property is static.
/// A step written as <c>"Name as Some.Type"</c> casts the property value to that type.
/// </param>
/// <param name="Requirement">Shown in SNAP004 when the path does not exist (no trailing period).</param>
internal sealed record TestFramework(string[] TestAttributes, string ContextType, string[] ArgumentsPath, string Requirement)
{
    public static readonly TestFramework[] All =
    [
        new(["TUnit.Core.TestAttribute"],
            "TUnit.Core.TestContext",
            ["Current", "Metadata", "TestDetails", "TestMethodArguments"],
            "Update TUnit to a supported version"),
        new(["Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute"],
            "Microsoft.VisualStudio.TestTools.UnitTesting.TestContext",
            ["Current", "TestData"],
            "MSTest 4.2 or later is required"),
        // [Test], [TestCase], [TestCaseSource], [Theory], ... share no base class, only these interfaces
        new(["NUnit.Framework.Interfaces.ISimpleTestBuilder", "NUnit.Framework.Interfaces.ITestBuilder"],
            "NUnit.Framework.TestContext",
            ["CurrentContext", "Test", "Arguments"],
            "Update NUnit to a supported version"),
        // v3 attributes implement IFactAttribute; FactAttribute also matches xUnit v2, which then gets SNAP004
        new(["Xunit.v3.IFactAttribute", "Xunit.FactAttribute"],
            "Xunit.TestContext",
            ["Current", "Test as Xunit.v3.IXunitTest", "TestMethodArguments"],
            "xUnit v3 is required"),
    ];

    /// <summary>Display form of the path, for diagnostics (for example <c>TestContext.Current.TestData</c>).</summary>
    public string DisplayPath
    {
        get
        {
            string path = ShortName(ContextType);
            foreach (string step in ArgumentsPath)
            {
                (string name, string? cast) = ParseStep(step);
                path += "." + name;
                if (cast is not null)
                {
                    path = $"({path} as {ShortName(cast)})";
                }
            }

            return path;
        }
    }

    /// <summary>Returns the framework whose test attribute (or a base or interface of it) is applied to the method.</summary>
    public static TestFramework? Find(IMethodSymbol method)
    {
        foreach (AttributeData attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass is not INamedTypeSymbol attributeClass)
            {
                continue;
            }

            IEnumerable<INamedTypeSymbol> types = BaseTypes(attributeClass).Concat(attributeClass.AllInterfaces);
            foreach (INamedTypeSymbol type in types)
            {
                string name = type.ToDisplayString();
                TestFramework? framework = All.FirstOrDefault(f => f.TestAttributes.Contains(name));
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
        string expression = "global::" + ContextType;
        for (int i = 0; i < ArgumentsPath.Length; i++)
        {
            (string name, string? cast) = ParseStep(ArgumentsPath[i]);
            IPropertySymbol? property = FindProperty(type, name);
            if (property is null || property.IsStatic != (i == 0))
            {
                return null;
            }

            ids.AddRange(GetExperimentalIds(property));
            type = property.Type;

            // Every step after the static first property is null-conditional
            expression += (i == 0 ? "." : "?.") + name;

            if (cast is not null)
            {
                type = compilation.GetTypeByMetadataName(cast);
                if (type is null)
                {
                    return null;
                }

                expression = $"({expression} as global::{cast})";
            }
        }

        experimentalIds = [.. ids.Distinct().OrderBy(id => id, System.StringComparer.Ordinal)];
        return expression;
    }

    private static (string Name, string? Cast) ParseStep(string step)
    {
        int index = step.IndexOf(" as ", System.StringComparison.Ordinal);
        return index < 0 ? (step, null) : (step[..index], step[(index + 4)..]);
    }

    private static string ShortName(string metadataName) => metadataName[(metadataName.LastIndexOf('.') + 1)..];

    private static IEnumerable<INamedTypeSymbol> BaseTypes(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            yield return current;
        }
    }

    // Interface members are not on the base type chain, so interfaces are searched too
    private static IPropertySymbol? FindProperty(ITypeSymbol type, string name)
    {
        IEnumerable<ITypeSymbol> types = type is INamedTypeSymbol named
            ? BaseTypes(named).Concat(type.AllInterfaces)
            : [type];

        return types
            .Select(t => t.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault())
            .FirstOrDefault(p => p is not null);
    }

    private static IEnumerable<string> GetExperimentalIds(ISymbol symbol) =>
        symbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == "System.Diagnostics.CodeAnalysis.ExperimentalAttribute")
            .Select(a => a.ConstructorArguments.FirstOrDefault().Value as string)
            .OfType<string>();
}
