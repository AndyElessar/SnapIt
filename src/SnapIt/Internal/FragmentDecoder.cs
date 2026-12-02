using System.Text;

namespace SnapIt.Internal;

/// <summary>
/// Decodes fragments of bytes one at a time. The decoder keeps state between fragments, so a
/// multi-byte character may be split across two fragments. A leading byte order mark of the encoding
/// is dropped; the mark of another encoding is not detected (design.md §5.5).
/// </summary>
internal sealed class FragmentDecoder(Encoding encoding)
{
    /// <summary>U+FEFF, the byte order mark as a decoded character.</summary>
    public const char ByteOrderMark = (char)0xFEFF;

    private readonly Decoder _decoder = encoding.GetDecoder();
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
