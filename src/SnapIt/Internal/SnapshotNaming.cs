using System.Collections;
using System.Globalization;
using System.Text;

namespace SnapIt.Internal;

/// <summary>Builds snapshot file names (design.md §7.1).</summary>
/// <remarks>
/// Names only use characters that need no quoting in PowerShell or bash: letters, digits and
/// <c>. _ - + = @</c>. <c>@</c> separates the parameter part and never appears anywhere else.
/// </remarks>
internal static class SnapshotNaming
{
    private const int MaxValueLength = 50;
    private const char Separator = '@';
    private const char CollectionSeparator = '+';

    /// <summary>Returns <c>baseName@p1=v1@p2=v2</c>; see <see cref="BuildSuffix"/>.</summary>
    public static string Build(string baseName, string?[] parameterNames, object?[]? values) =>
        baseName + BuildSuffix(baseName, parameterNames, values);

    /// <summary>
    /// Returns <c>@p1=v1@p2=v2</c>. A null entry in <paramref name="parameterNames"/> marks a parameter
    /// that is excluded from the name (for example a <see cref="CancellationToken"/>).
    /// </summary>
    /// <remarks>
    /// <paramref name="values"/> may contain a value for every parameter, or only for the included ones
    /// (TUnit, for example, does not report the injected <see cref="CancellationToken"/>).
    /// </remarks>
    /// <param name="baseName">Only used in the error message.</param>
    public static string BuildSuffix(string baseName, string?[] parameterNames, object?[]? values) =>
        BuildSuffix(baseName, parameterNames, values, raw: false);

    /// <summary>
    /// Like <see cref="BuildSuffix(string, string?[], object?[])"/>, but values are neither sanitized
    /// nor cut. Two different raw suffixes that give the same file name are a collision.
    /// </summary>
    public static string BuildRawSuffix(string baseName, string?[] parameterNames, object?[]? values) =>
        BuildSuffix(baseName, parameterNames, values, raw: true);

    private static string BuildSuffix(string baseName, string?[] parameterNames, object?[]? values, bool raw)
    {
        string[] included = [.. parameterNames.OfType<string>()];
        bool hasAllValues = values?.Length == parameterNames.Length;

        if (values is null || (!hasAllValues && values.Length != included.Length))
        {
            throw new SnapshotConfigurationException(
                $"Could not get the argument values of the current test for snapshot '{baseName}'. " +
                $"Expected {included.Length} values but got {values?.Length.ToString(CultureInfo.InvariantCulture) ?? "none"}.");
        }

        StringBuilder sb = new();
        int valueIndex = 0;
        for (int i = 0; i < parameterNames.Length; i++)
        {
            if (parameterNames[i] is { } name)
            {
                object? value = values[hasAllValues ? i : valueIndex++];
                sb.Append(Separator).Append(name).Append('=').Append(raw ? FormatRawValue(value) : FormatValue(value));
            }
        }

        return sb.ToString();
    }

    /// <summary>Suffix for <c>WithParameterName</c>: <c>@name</c>, or empty for an empty name.</summary>
    public static string ParameterNameSuffix(string name) =>
        name.Length == 0 ? "" : Separator + SanitizeName(name);

    /// <summary>Replaces every character that is not shell-safe with <c>_</c>. No length limit.</summary>
    public static string SanitizeName(string name) => Sanitize(name, int.MaxValue);

    internal static string FormatValue(object? value) => Sanitize(FormatRawValue(value), MaxValueLength);

    /// <summary>The value as text, before it is made shell-safe and cut.</summary>
    private static string FormatRawValue(object? value) => value switch
    {
        null => "null",
        string s => s,
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        IEnumerable e => string.Join(CollectionSeparator, e.Cast<object?>().Select(FormatRawValue)),
        _ => value.ToString() ?? "",
    };

    private static string Sanitize(string text, int maxLength)
    {
        StringBuilder sb = new(Math.Min(text.Length, maxLength));
        foreach (char c in text)
        {
            if (sb.Length == maxLength)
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
