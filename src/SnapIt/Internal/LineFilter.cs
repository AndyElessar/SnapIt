using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace SnapIt.Internal;

/// <summary>Returns the line after a line-mode <c>Replace</c>.</summary>
internal delegate ReadOnlySpan<char> LineReplacer(ReadOnlySpan<char> line);

/// <summary>
/// One step of the line-mode pipeline (design.md §6.2): a filter with a <see cref="Predicate"/>, or a
/// <c>Replace</c> with a replacer. <see cref="CreateReplacer"/> is called once per run, so a replacer
/// with state (numbered placeholders) starts again each time.
/// </summary>
internal sealed record LineFilter(LineFilterKind Kind, LinePredicate? Predicate, Func<LineReplacer>? CreateReplacer = null)
{
    public static LineFilter ForReplace(Regex regex, string replacement)
    {
        ArgumentNullException.ThrowIfNull(regex);
        ArgumentNullException.ThrowIfNull(replacement);

        // Most lines do not match, so they are not copied
        return Stateless(line => regex.IsMatch(line) ? regex.Replace(line.ToString(), replacement) : line);
    }

    public static LineFilter ForReplace(Regex regex, MatchEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(regex);
        ArgumentNullException.ThrowIfNull(evaluator);
        return Stateless(line => regex.IsMatch(line) ? regex.Replace(line.ToString(), evaluator) : line);
    }

    public static LineFilter ForReplace(string oldValue, string newValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(oldValue);
        ArgumentNullException.ThrowIfNull(newValue);
        return Stateless(line =>
            line.Contains(oldValue, StringComparison.Ordinal) ? line.ToString().Replace(oldValue, newValue, StringComparison.Ordinal) : line);
    }

    /// <summary>Replaces each match with a numbered placeholder; the numbers are shared by the lines of one run.</summary>
    public static LineFilter ForNumbered(Regex regex, string name) =>
        new(LineFilterKind.Replace, null, () =>
        {
            MatchEvaluator next = new Numbering(name).Next;
            return line => regex.IsMatch(line) ? regex.Replace(line.ToString(), next) : line;
        });

    private static LineFilter Stateless(LineReplacer replacer) => new(LineFilterKind.Replace, null, () => replacer);
}

internal enum LineFilterKind
{
    /// <summary>Drops matching lines.</summary>
    Exclude,

    /// <summary>Drops lines that do not match.</summary>
    Include,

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

    // Created for this run; null for steps that are not a Replace
    private readonly LineReplacer?[] _replacers = [.. filters.Select(f => f.CreateReplacer?.Invoke())];

    /// <summary>
    /// True once a To filter has matched and every From/To before it has matched too: no later line
    /// can pass, so reading can stop. A From/To before it that still searches needs the later lines,
    /// as in <c>To(c).To(b)</c>, where the line for b comes first.
    /// </summary>
    public bool IsFinished
    {
        get
        {
            for (int i = 0; i < filters.Length; i++)
            {
                if (filters[i].Kind is LineFilterKind.From or LineFilterKind.To)
                {
                    if (!_matched[i])
                    {
                        return false;
                    }

                    if (filters[i].Kind == LineFilterKind.To)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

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
                    line = _replacers[i]!(line);
                    break;

                case LineFilterKind.Exclude when filter.Predicate!(line):
                case LineFilterKind.Include when !filter.Predicate!(line):
                    return false;

                case LineFilterKind.From when !_matched[i]:
                    if (!filter.Predicate!(line))
                    {
                        return false;
                    }

                    _matched[i] = true;
                    break;

                case LineFilterKind.To when _matched[i]:
                    return false;   // After the marker: only the steps before this one still see the line

                case LineFilterKind.To when filter.Predicate!(line):
                    _matched[i] = true;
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
