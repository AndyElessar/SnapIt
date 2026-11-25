using System.Text;

namespace SnapIt.Internal;

/// <summary>
/// Decodes UTF-8 fragments into one string. The decoder keeps state between fragments, so a
/// multi-byte character may be split across two fragments. A leading byte order mark is dropped.
/// </summary>
internal sealed class Utf8FragmentDecoder
{
    /// <summary>U+FEFF, the byte order mark as a decoded character.</summary>
    private const char ByteOrderMark = (char)0xFEFF;

    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    private readonly StringBuilder _text = new();
    private char[] _buffer = [];

    public void Append(ReadOnlySpan<byte> fragment) => Decode(fragment, flush: false);

    public string Finish()
    {
        Decode([], flush: true);
        return _text.Length > 0 && _text[0] == ByteOrderMark ? _text.ToString(1, _text.Length - 1) : _text.ToString();
    }

    private void Decode(ReadOnlySpan<byte> bytes, bool flush)
    {
        int count = _decoder.GetCharCount(bytes, flush);
        if (_buffer.Length < count)
        {
            _buffer = new char[count];
        }

        int written = _decoder.GetChars(bytes, _buffer, flush);
        _text.Append(_buffer, 0, written);
    }
}
