namespace SnapIt.Internal;

/// <summary>
/// Reads the expected file one char at a time: normalizes \r\n and \r to \n, and ignores the
/// final newline.
/// </summary>
internal sealed class NormalizedReader(TextReader reader) : IDisposable
{
    private const int None = -2;
    private int _peeked = None;

    /// <summary>Reads the next normalized char; returns -1 at the end.</summary>
    public int Read()
    {
        int c = _peeked != None ? _peeked : ReadRaw();
        _peeked = None;

        if (c == '\n')
        {
            // The final newline is not part of the content
            int next = ReadRaw();
            if (next == -1)
            {
                return -1;
            }

            _peeked = next;
        }

        return c;
    }

    private int ReadRaw()
    {
        int c = reader.Read();
        if (c == '\r')
        {
            if (reader.Peek() == '\n')
            {
                reader.Read();
            }

            return '\n';
        }

        return c;
    }

    public void Dispose() => reader.Dispose();
}
