using System.Globalization;
using System.Text.RegularExpressions;

namespace SnapIt.Internal;

/// <summary>
/// Gives each different value a numbered placeholder (<c>Guid_1</c>, <c>Guid_2</c>, ...) in order of
/// first appearance, ignoring case. One instance covers one run of one scrubber (design.md §6.3).
/// <paramref name="key"/> gives the text that decides if two matches are the same value; without it,
/// that is the matched text.
/// </summary>
internal sealed partial class Numbering(string name, Func<Match, string>? key = null)
{
    /// <summary>
    /// A hyphenated GUID that is not part of a longer run of letters or digits. An underscore may
    /// touch it (<c>id_3f2a...</c>), which <c>\b</c> would not allow.
    /// </summary>
    [GeneratedRegex(@"(?<![0-9A-Za-z])[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}(?![0-9A-Za-z])")]
    public static partial Regex Guid { get; }

    /// <summary>
    /// An ISO 8601 date-time: <c>yyyy-MM-ddTHH:mm:ss</c>, then an optional fraction, then an optional
    /// <c>Z</c> or offset. Like <see cref="Guid"/>, it is not part of a longer run of letters or digits.
    /// Only the shape is checked, not the ranges of the fields.
    /// </summary>
    /// <remarks>
    /// The fraction is atomic: without that, <c>...11.5x</c> would match up to the seconds and leave
    /// <c>.5x</c>. The plus sign of an offset can be <c>\u002B</c>, which is how the default encoder
    /// of System.Text.Json writes it inside a string. A comma does not start a fraction, because in
    /// <c>...11,200,OK</c> the digits can be the next field. A sign that starts the next date
    /// (<c>...11-2027-01-01T...</c>) is not an offset.
    /// </remarks>
    [GeneratedRegex(@"(?<![0-9A-Za-z])[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?>(?:\.(?<fraction>[0-9]+))?)(?<offset>Z|(?:[+-]|\\u002[Bb])(?![0-9]{4}-[0-9]{2}-[0-9]{2})[0-9]{2}:?[0-9]{2})?(?![0-9A-Za-z])")]
    public static partial Regex IsoDateTime { get; }

    private readonly Dictionary<string, string> _placeholders = new(StringComparer.OrdinalIgnoreCase);

    public static Numbering ForGuids() => new("Guid");

    public static Numbering ForDateTimes() => new("DateTime", DateTimeKey);

    /// <summary>The placeholder of the matched value; usable as a <see cref="MatchEvaluator"/>.</summary>
    public string Next(Match match)
    {
        string value = key is null ? match.Value : key(match);
        if (!_placeholders.TryGetValue(value, out string? placeholder))
        {
            placeholder = name + "_" + (_placeholders.Count + 1).ToString(CultureInfo.InvariantCulture);
            _placeholders.Add(value, placeholder);
        }

        return placeholder;
    }

    /// <summary>
    /// The instant of a <see cref="IsoDateTime"/> match that has <c>Z</c> or an offset, so the same instant
    /// gets the same number in every form. A match without an offset has no instant: its key is its
    /// text. Zeros at the end of the fraction are ignored in both cases.
    /// </summary>
    private static string DateTimeKey(Match match)
    {
        ReadOnlySpan<char> seconds = match.ValueSpan[..19];   // yyyy-MM-ddTHH:mm:ss
        ReadOnlySpan<char> fraction = match.Groups["fraction"].ValueSpan.TrimEnd('0');
        ReadOnlySpan<char> offset = match.Groups["offset"].ValueSpan;

        // The fields can be out of range (month 13): then the text is the key too
        if (offset.IsEmpty || !DateTime.TryParseExact(seconds, "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime local))
        {
            return string.Concat(seconds, ".", fraction, offset);
        }

        long minutes = 0;
        if (offset is not "Z")
        {
            // +hh:mm, +hhmm, or the same with an escaped plus sign
            ReadOnlySpan<char> hours = offset[..^2].TrimEnd(':')[^2..];
            minutes = (int.Parse(hours, NumberStyles.None, CultureInfo.InvariantCulture) * 60)
                + int.Parse(offset[^2..], NumberStyles.None, CultureInfo.InvariantCulture);
            if (offset[0] == '-')
            {
                minutes = -minutes;
            }
        }

        // The fraction stays text, so more than the 7 digits of a tick are kept
        long ticks = local.Ticks - (minutes * TimeSpan.TicksPerMinute);
        Span<char> text = stackalloc char[20];   // The longest long, with its sign
        ticks.TryFormat(text, out int length, provider: CultureInfo.InvariantCulture);
        return string.Concat(text[..length], ".", fraction);
    }
}
