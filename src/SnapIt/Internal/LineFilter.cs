using System.Collections.Immutable;

namespace SnapIt.Internal;

/// <summary>One step of the line-mode pipeline (design.md §6.2).</summary>
internal sealed record LineFilter(LineFilterKind Kind, LinePredicate Predicate);

internal enum LineFilterKind
{
    /// <summary>Drops matching lines.</summary>
    Exclude,

    /// <summary>Drops lines until the first match; the matching line is kept.</summary>
    From,

    /// <summary>Keeps lines up to and including the first match; drops the rest.</summary>
    To,
}

/// <summary>Runs the filters over a stream of lines, keeping the per-filter state.</summary>
internal sealed class LinePipeline(ImmutableArray<LineFilter> filters)
{
    // From: the marker was found. To: the marker was found, so every later line is dropped.
    private readonly bool[] _matched = new bool[filters.Length];

    /// <summary>True once a To filter has matched: no later line can pass, so reading can stop.</summary>
    public bool IsFinished { get; private set; }

    /// <summary>Returns whether the line is kept. Filters run in call order.</summary>
    public bool Pass(ReadOnlySpan<char> line)
    {
        for (int i = 0; i < filters.Length; i++)
        {
            LineFilter filter = filters[i];
            switch (filter.Kind)
            {
                case LineFilterKind.Exclude when filter.Predicate(line):
                    return false;

                case LineFilterKind.From when !_matched[i]:
                    if (!filter.Predicate(line))
                    {
                        return false;
                    }

                    _matched[i] = true;
                    break;

                case LineFilterKind.To when filter.Predicate(line):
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
            if (filters[i].Kind != LineFilterKind.Exclude && !_matched[i])
            {
                return $"{filters[i].Kind}: no line matched the marker";
            }
        }

        return null;
    }
}
