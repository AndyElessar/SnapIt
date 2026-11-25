using System.Collections;
using System.Globalization;
using System.Text;

namespace SnapIt.Internal;

/// <summary>Builds the parameter suffix of a snapshot file name (design.md §7.1).</summary>
/// <remarks>
/// Names only use characters that need no quoting in PowerShell or bash: letters, digits and
/// <c>. _ - + = @</c>. <c>@</c> separates parameters and never appears inside a value.
/// </remarks>
internal static class SnapshotNaming
{
    private const int MaxValueLength = 50;
    private const char Separator = '@';
    private const char CollectionSeparator = '+';

    /// <summary>
    /// Returns <c>baseName@p1=v1@p2=v2</c>. A null entry in <paramref name="parameterNames"/> marks a
    /// parameter that is excluded from the name (for example a <see cref="CancellationToken"/>).
    /// </summary>
    /// <remarks>
    /// <paramref name="values"/> may contain a value for every parameter, or only for the included ones
    /// (TUnit, for example, does not report the injected <see cref="CancellationToken"/>).
    /// </remarks>
    public static string Build(string baseName, string?[] parameterNames, object?[]? values)
    {
        string[] included = [.. parameterNames.OfType<string>()];
        bool hasAllValues = values?.Length == parameterNames.Length;

        if (values is null || (!hasAllValues && values.Length != included.Length))
        {
            throw new SnapshotConfigurationException(
                $"Could not get the argument values of the current test for snapshot '{baseName}'. " +
                $"Expected {included.Length} values but got {values?.Length.ToString(CultureInfo.InvariantCulture) ?? "none"}.");
        }

        StringBuilder sb = new(baseName);
        int valueIndex = 0;
        for (int i = 0; i < parameterNames.Length; i++)
        {
            if (parameterNames[i] is { } name)
            {
                sb.Append(Separator).Append(name).Append('=').Append(FormatValue(values[hasAllValues ? i : valueIndex++]));
            }
        }

        return sb.ToString();
    }

    internal static string FormatValue(object? value)
    {
        string text = value switch
        {
            null => "null",
            string s => s,
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            IEnumerable e => string.Join(CollectionSeparator, e.Cast<object?>().Select(FormatValue)),
            _ => value.ToString() ?? "",
        };

        return Sanitize(text);
    }

    private static string Sanitize(string text)
    {
        StringBuilder sb = new(Math.Min(text.Length, MaxValueLength));
        foreach (char c in text)
        {
            if (sb.Length == MaxValueLength)
            {
                break;
            }

            sb.Append(IsSafe(c) ? c : '_');
        }

        return sb.ToString();
    }

    private static bool IsSafe(char c) =>
        char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or '+' or '=';
}
