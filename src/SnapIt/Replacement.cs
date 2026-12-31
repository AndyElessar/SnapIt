using System.Text.RegularExpressions;
using SnapIt.Internal;

namespace SnapIt;

/// <summary>
/// One replacement that works on every snapshot builder, so a set of scrubbers can be shared as one
/// array: <c>Snap(log).Replace(Scrubbers)</c> (design.md §6.3). On each builder it does what the
/// <c>Replace</c> overload with the same arguments does. Immutable.
/// </summary>
public sealed class Replacement
{
    private Replacement(Func<WholeSnap, WholeSnap> whole, LineFilter line)
    {
        Whole = whole;
        Line = line;
    }

    /// <inheritdoc cref="WholeSnap.Replace(Regex, string)"/>
    public Replacement(Regex regex, string replacement)
        : this(s => s.Replace(regex, replacement), LineFilter.ForReplace(regex, replacement))
    {
    }

    /// <inheritdoc cref="WholeSnap.Replace(Regex, MatchEvaluator)"/>
    public Replacement(Regex regex, MatchEvaluator evaluator)
        : this(s => s.Replace(regex, evaluator), LineFilter.ForReplace(regex, evaluator))
    {
    }

    /// <inheritdoc cref="WholeSnap.Replace(string, string)"/>
    public Replacement(string oldValue, string newValue)
        : this(s => s.Replace(oldValue, newValue), LineFilter.ForReplace(oldValue, newValue))
    {
    }

    /// <summary>The same as <c>ScrubGuids()</c>. Numbering starts again for each snapshot.</summary>
    public static Replacement Guids { get; } = new(s => s.ScrubGuids(), LineFilter.ForNumbered(Numbering.Guid, Numbering.ForGuids));

    /// <summary>The same as <c>ScrubDateTimes()</c>. Numbering starts again for each snapshot.</summary>
    public static Replacement DateTimes { get; } = new(s => s.ScrubDateTimes(), LineFilter.ForNumbered(Numbering.IsoDateTime, Numbering.ForDateTimes));

    /// <summary>The whole-mode step.</summary>
    internal Func<WholeSnap, WholeSnap> Whole { get; }

    /// <summary>The line-mode step; its argument checks ran when this was created.</summary>
    internal LineFilter Line { get; }
}
