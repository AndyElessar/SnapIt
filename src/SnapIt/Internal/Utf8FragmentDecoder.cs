using System.Text;

namespace SnapIt.Internal;

/// <summary>
/// Decodes UTF-8 fragments one at a time. The decoder keeps state between fragments, so a
/// multi-byte character may be split across two fragments. A leading byte order mark is dropped.
/// </summary>
internal sealed class Utf8FragmentDecoder
{
    /// <summary>U+FEFF, the byte order mark as a decoded character.</summary>
    private const char ByteOrderMark = (char)0xFEFF;

    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    private char[] _buffer = [];
    private bool _started;

    /// <summary>
    /// Decodes the next fragment. The result is only valid until the next call. Pass
    /// <paramref name="flush"/> for the last fragment, or with an empty fragment after it.
    /// </summary>
    public ReadOnlyMemory<char> Decode(ReadOnlySpan<byte> fragment, bool flush = false)
    {
        int count = _decoder.GetCharCount(fragment, flush);
        if (_buffer.Length < count)
        {
            _buffer = new char[count];
        }

        ReadOnlyMemory<char> chars = _buffer.AsMemory(0, _decoder.GetChars(fragment, _buffer, flush));
        if (!_started && !chars.IsEmpty)
        {
            _started = true;
            if (chars.Span[0] == ByteOrderMark)
            {
                chars = chars[1..];
            }
        }

        return chars;
    }
}
