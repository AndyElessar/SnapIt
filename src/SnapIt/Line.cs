using System.Text.RegularExpressions;

namespace SnapIt;

/// <summary>
/// Ready-made <see cref="LinePredicate"/>s for <c>Exclude</c>, <c>From</c> and <c>To</c> in line mode,
/// for example <c>.From(Line.Contains("#region"))</c> (design.md §6.2). Text is compared ordinally;
/// write a lambda for anything else.
/// </summary>
public static class Line
{
    /// <summary>Matches a line that is empty or only white space.</summary>
    public static LinePredicate IsBlank { get; } = static line => line.IsWhiteSpace();

    /// <summary>Matches a line that contains <paramref name="value"/>.</summary>
    public static LinePredicate Contains(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        return line => line.Contains(value, StringComparison.Ordinal);
    }

    /// <summary>Matches a line that starts with <paramref name="value"/>.</summary>
    public static LinePredicate StartsWith(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        return line => line.StartsWith(value, StringComparison.Ordinal);
    }

    /// <summary>Matches a line that ends with <paramref name="value"/>.</summary>
    public static LinePredicate EndsWith(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        return line => line.EndsWith(value, StringComparison.Ordinal);
    }

    /// <summary>Matches a line that is exactly <paramref name="value"/>; an empty value matches an empty line.</summary>
    public static LinePredicate Is(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return line => line.SequenceEqual(value);
    }

    /// <summary>Matches a line in which <paramref name="regex"/> finds a match.</summary>
    public static LinePredicate Matches(Regex regex)
    {
        ArgumentNullException.ThrowIfNull(regex);
        return line => regex.IsMatch(line);
    }
}
