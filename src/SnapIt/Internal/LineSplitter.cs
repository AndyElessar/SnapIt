using System.Collections.Immutable;

namespace SnapIt.Internal;

/// <summary>
/// Splits content into lines on a set of separators, one line at a time. At each position the
/// earliest separator wins; when several start at the same position, the longest wins (so "\r\n" is
/// one separator, not "\r" plus "\n"). A separator at the very end does not start an empty last line.
/// </summary>
internal ref struct LineSplitter
{
    public static readonly ImmutableArray<string> DefaultSeparators = ["\r\n", "\n", "\r"];

    private readonly ReadOnlySpan<char> _content;
    private readonly ImmutableArray<string> _separators;
    private readonly int[] _next;   // Cached next position of each separator; -1 when there is none
    private int _position;

    /// <summary>Checks user-given separators for <c>Split(...)</c> and copies them.</summary>
    public static ImmutableArray<string> ValidateSeparators(ReadOnlySpan<string> separators)
    {
        if (separators.IsEmpty)
        {
            throw new ArgumentException("At least one separator is required.", nameof(separators));
        }

        foreach (string separator in separators)
        {
            ArgumentException.ThrowIfNullOrEmpty(separator, nameof(separators));
        }

        return [.. separators];
    }

    public LineSplitter(ReadOnlySpan<char> content, ImmutableArray<string> separators)
    {
        _content = content;
        _separators = separators;
        _next = new int[separators.Length];
        Array.Fill(_next, -2);   // -2: not searched yet
    }

    public bool TryNext(out ReadOnlySpan<char> line)
    {
        if (_position >= _content.Length)
        {
            line = default;
            return false;
        }

        int start = -1;
        int length = 0;
        for (int i = 0; i < _separators.Length; i++)
        {
            int next = NextOf(i);
            if (next >= 0 && (start < 0 || next < start || (next == start && _separators[i].Length > length)))
            {
                start = next;
                length = _separators[i].Length;
            }
        }

        if (start < 0)
        {
            line = _content[_position..];
            _position = _content.Length;
        }
        else
        {
            line = _content[_position..start];
            _position = start + length;
        }

        return true;
    }

    /// <summary>Next position of separator <paramref name="i"/> at or after the current position.</summary>
    private int NextOf(int i)
    {
        // A cached position is reused until the reader moves past it, so each separator is searched
        // only as often as it occurs
        if (_next[i] == -2 || (_next[i] >= 0 && _next[i] < _position))
        {
            int found = _content[_position..].IndexOf(_separators[i]);
            _next[i] = found < 0 ? -1 : _position + found;
        }

        return _next[i];
    }
}
