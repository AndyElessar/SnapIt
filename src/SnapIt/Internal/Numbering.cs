using System.Globalization;
using System.Text.RegularExpressions;

namespace SnapIt.Internal;

/// <summary>
/// Gives each different value a numbered placeholder (<c>Guid_1</c>, <c>Guid_2</c>, ...) in order of
/// first appearance, ignoring case. One instance covers one run of one scrubber (design.md §6.3).
/// </summary>
internal sealed partial class Numbering(string name)
{
    /// <summary>
    /// A hyphenated GUID that is not part of a longer run of letters or digits. An underscore may
    /// touch it (<c>id_3f2a...</c>), which <c>\b</c> would not allow.
    /// </summary>
    [GeneratedRegex(@"(?<![0-9A-Za-z])[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}(?![0-9A-Za-z])")]
    public static partial Regex Guid { get; }

    private readonly Dictionary<string, string> _placeholders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The placeholder of the matched value; usable as a <see cref="MatchEvaluator"/>.</summary>
    public string Next(Match match)
    {
        if (!_placeholders.TryGetValue(match.Value, out string? placeholder))
        {
            placeholder = name + "_" + (_placeholders.Count + 1).ToString(CultureInfo.InvariantCulture);
            _placeholders.Add(match.Value, placeholder);
        }

        return placeholder;
    }
}
