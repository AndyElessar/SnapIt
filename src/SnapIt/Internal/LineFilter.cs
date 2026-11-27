using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace SnapIt.Internal;

/// <summary>Returns the line after a line-mode <c>Replace</c>.</summary>
internal delegate ReadOnlySpan<char> LineReplacer(ReadOnlySpan<char> line);

/// <summary>
/// One step of the line-mode pipeline (design.md §6.2): a filter with a <see cref="Predicate"/>, or a
/// <c>Replace</c> with a <see cref="Replacer"/>.
/// </summary>
internal sealed record LineFilter(LineFilterKind Kind, LinePredicate? Predicate, LineReplacer? Replacer = null)
{
    public static LineFilter ForReplace(Regex regex, string replacement)
    {
        ArgumentNullException.ThrowIfNull(regex);
        ArgumentNullException.ThrowIfNull(replacement);

        // Most lines do not match, so they are not copied
        return new(LineFilterKind.Replace, null, line => regex.IsMatch(line) ? regex.Replace(line.ToString(), replacement) : line);
    }

    public static LineFilter ForReplace(string oldValue, string newValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(oldValue);
        ArgumentNullException.ThrowIfNull(newValue);
        return new(LineFilterKind.Replace, null, line =>
            line.Contains(oldValue, StringComparison.Ordinal) ? line.ToString().Replace(oldValue, newValue, StringComparison.Ordinal) : line);
    }
}

internal enum LineFilterKind
{
    /// <summary>Drops matching lines.</summary>
    Exclude,

    /// <summary>Drops lines until the first match; the matching line is kept.</summary>
    From,

    /// <summary>Keeps lines up to and including the first match; drops the rest.</summary>
    To,

    /// <summary>Changes the line; later steps see the result (design.md §6.3).</summary>
    Replace,
}

/// <summary>Runs the filters over a stream of lines, keeping the per-filter state.</summary>
internal sealed class LinePipeline(ImmutableArray<LineFilter> filters)
{
    // From: the marker was found. To: the marker was found, so every later line is dropped.
    private readonly bool[] _matched = new bool[filters.Length];

    /// <summary>True once a To filter has matched: no later line can pass, so reading can stop.</summary>
    public bool IsFinished { get; private set; }

    /// <summary>
    /// Returns whether the line is kept. Steps run in call order; a <c>Replace</c> changes
    /// <paramref name="line"/> for the steps after it.
    /// </summary>
    public bool Pass(ref ReadOnlySpan<char> line)
    {
        for (int i = 0; i < filters.Length; i++)
        {
            LineFilter filter = filters[i];
            switch (filter.Kind)
            {
                case LineFilterKind.Replace:
                    line = filter.Replacer!(line);
                    break;

                case LineFilterKind.Exclude when filter.Predicate!(line):
                    return false;

                case LineFilterKind.From when !_matched[i]:
                    if (!filter.Predicate!(line))
                    {
                        return false;
                    }

                    _matched[i] = true;
                    break;

                case LineFilterKind.To when filter.Predicate!(line):
                    _matched[i] = true;
                    IsFinished = true;
                    break;
            }
        }

        return true;
    }

    /// <summary>Returns an error for the first From/To filter whose marker was never found; null when all were.</summary>
    public string? GetError()
    {
        for (int i = 0; i < filters.Length; i++)
        {
            if (filters[i].Kind is LineFilterKind.From or LineFilterKind.To && !_matched[i])
            {
                return $"{filters[i].Kind}: no line matched the marker";
            }
        }

        return null;
    }
}
