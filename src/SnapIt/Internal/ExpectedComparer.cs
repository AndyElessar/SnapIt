using System.Buffers;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SnapIt.Internal;

/// <summary>
/// Compares content with the expected file, which is read block by block into pooled buffers
/// (design.md §8). Gives the same result as comparing whole strings after normalizing both sides
/// (\r\n and \r become \n) and dropping one final newline from each (design.md §7.3).
/// </summary>
internal sealed class ExpectedComparer : IDisposable
{
    private const int DefaultBufferSize = 32 * 1024;

    private readonly SafeFileHandle _handle;
    private readonly long _length;
    private readonly int _bufferSize;
    private readonly byte[] _bytes;
    private readonly char[] _chars;   // The current block: decoded and normalized
    private Decoder? _decoder;        // Chosen from the byte order mark by the first block
    private long _offset;             // Next byte to read
    private int _start;               // The part of _chars that is not compared yet
    private int _end;
    private bool _atEnd;

    // On each side: the last char was \r (already counted as \n), so a \n right after it is skipped;
    // and a \n is held back until more text follows, because the final newline is not compared
    private bool _expectedPendingCR;
    private bool _expectedHeldNewline;
    private bool _contentPendingCR;
    private bool _contentHeldNewline;
    private bool _mismatch;
    private bool _disposed;

    private ExpectedComparer(SafeFileHandle handle, int bufferSize)
    {
        _handle = handle;
        _length = RandomAccess.GetLength(handle);
        _bufferSize = bufferSize;
        _bytes = ArrayPool<byte>.Shared.Rent(bufferSize);
        _chars = ArrayPool<char>.Shared.Rent(bufferSize + 2);   // A held \n, and one char more than bytes
    }

    /// <summary>The number of normalized chars that were the same on both sides, counted from the start.</summary>
    public long Matched { get; private set; }

    /// <summary>Returns null when the file, or its directory, does not exist.</summary>
    /// <param name="bufferSize">Bytes per block, at least 4 (the longest byte order mark). Only tests set it.</param>
    public static ExpectedComparer? Open(string path, int bufferSize = DefaultBufferSize)
    {
        SafeFileHandle? handle = ExpectedFile.Open(path, static p => File.OpenHandle(p));
        return handle is null ? null : new(handle, bufferSize);
    }

    /// <summary>
    /// Compares the next part of the content, which does not need to be normalized. The content may
    /// be cut anywhere. Returns false once a difference was found.
    /// </summary>
    public bool Append(ReadOnlySpan<char> text)
    {
        if (_contentPendingCR && !text.IsEmpty)
        {
            _contentPendingCR = false;
            if (text[0] == '\n')
            {
                text = text[1..];
            }
        }

        // Runs without \r are compared as they are; each \r\n or \r between them is one \n
        while (!_mismatch && !text.IsEmpty)
        {
            int cr = text.IndexOf('\r');
            if (cr < 0)
            {
                CompareRun(text);
                break;
            }

            CompareRun(text[..cr]);
            CompareRun("\n");
            text = text[(cr + 1)..];
            if (text.IsEmpty)
            {
                _contentPendingCR = true;
            }
            else if (text[0] == '\n')
            {
                text = text[1..];
            }
        }

        return !_mismatch;
    }

    /// <summary>Ends the content. Returns whether all of it matched and the expected file has no text left.</summary>
    public bool Complete()
    {
        // A \n still held back is the content's final newline, which is not compared
        if (!_mismatch && Fill())
        {
            _mismatch = true;
        }

        return !_mismatch;
    }

    /// <summary>
    /// Starts the file again from the beginning, for <see cref="Read"/>. The comparison is over: the
    /// streamed path uses this to write the part of the content that matched (design.md §8).
    /// </summary>
    public void Rewind()
    {
        _decoder = null;
        _offset = 0;
        _start = 0;
        _end = 0;
        _atEnd = false;
        _expectedPendingCR = false;
        _expectedHeldNewline = false;
    }

    /// <summary>
    /// Returns the next normalized text of the file, at most <paramref name="max"/> chars; empty at
    /// the end. The result is only valid until the next call.
    /// </summary>
    public ReadOnlySpan<char> Read(long max)
    {
        if (!Fill())
        {
            return default;
        }

        int length = (int)Math.Min(max, _end - _start);
        ReadOnlySpan<char> text = _chars.AsSpan(_start, length);
        _start += length;
        return text;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _handle.Dispose();
        ArrayPool<byte>.Shared.Return(_bytes);
        ArrayPool<char>.Shared.Return(_chars);
    }

    /// <summary>Compares text without \r, holding back a \n at its end.</summary>
    private void CompareRun(ReadOnlySpan<char> run)
    {
        if (run.IsEmpty)
        {
            return;
        }

        if (_contentHeldNewline)
        {
            _contentHeldNewline = false;
            CompareWithExpected("\n");
        }

        if (run[^1] == '\n')
        {
            _contentHeldNewline = true;
            run = run[..^1];
        }

        CompareWithExpected(run);
    }

    private void CompareWithExpected(ReadOnlySpan<char> text)
    {
        while (!_mismatch && !text.IsEmpty)
        {
            if (!Fill())
            {
                _mismatch = true;   // The content is longer
                return;
            }

            int length = Math.Min(text.Length, _end - _start);
            int same = text[..length].CommonPrefixLength(_chars.AsSpan(_start, length));
            Matched += same;
            _start += same;
            _mismatch = same < length;
            text = text[length..];
        }
    }

    /// <summary>Makes sure the current block has text left; returns false at the end of the file.</summary>
    private bool Fill()
    {
        while (_start == _end && !_atEnd)
        {
            ReadBlock();
        }

        return _start < _end;
    }

    private void ReadBlock()
    {
        int count = 0;
        if (_expectedHeldNewline)
        {
            _expectedHeldNewline = false;
            _chars[count++] = '\n';
        }

        int read = RandomAccess.Read(_handle, _bytes.AsSpan(0, _bufferSize), _offset);
        _offset += read;
        _atEnd = read == 0 || _offset >= _length;

        ReadOnlySpan<byte> bytes = _bytes.AsSpan(0, read);
        if (_decoder is null)
        {
            _decoder = DetectEncoding(bytes, out int preamble).GetDecoder();
            bytes = bytes[preamble..];
        }

        // The decoder keeps the bytes of a character that is cut off at the end of the block
        int decoded = _decoder.GetChars(bytes, _chars.AsSpan(count), flush: _atEnd);
        count += Normalize(_chars.AsSpan(count, decoded));

        // A \n at the end waits for the next block; at the end of the file it is the final newline
        if (count > 0 && _chars[count - 1] == '\n')
        {
            count--;
            _expectedHeldNewline = !_atEnd;
        }

        _start = 0;
        _end = count;
    }

    /// <summary>\r\n and \r become \n, in place; returns the new length. Text without \r is not touched.</summary>
    private int Normalize(Span<char> chars)
    {
        int read = 0;
        if (_expectedPendingCR && !chars.IsEmpty)
        {
            _expectedPendingCR = false;
            if (chars[0] == '\n')
            {
                read = 1;
            }
        }

        int write = 0;
        while (true)
        {
            Span<char> rest = chars[read..];
            int cr = rest.IndexOf('\r');
            if (cr < 0)
            {
                if (read != write)
                {
                    rest.CopyTo(chars[write..]);
                }

                return write + rest.Length;
            }

            if (read != write)
            {
                rest[..cr].CopyTo(chars[write..]);
            }

            write += cr;
            chars[write++] = '\n';
            read += cr + 1;
            if (read == chars.Length)
            {
                _expectedPendingCR = true;
                return write;
            }

            if (chars[read] == '\n')
            {
                read++;
            }
        }
    }

    /// <summary>The byte order marks that <see cref="StreamReader"/> detects; UTF-8 without one.</summary>
    private static Encoding DetectEncoding(ReadOnlySpan<byte> bytes, out int preamble)
    {
        if (bytes.StartsWith<byte>([0xEF, 0xBB, 0xBF]))
        {
            preamble = 3;
            return SnapshotSession.Utf8NoBom;
        }

        if (bytes.StartsWith<byte>([0xFF, 0xFE, 0, 0]))
        {
            preamble = 4;
            return Encoding.UTF32;
        }

        if (bytes.StartsWith<byte>([0, 0, 0xFE, 0xFF]))
        {
            preamble = 4;
            return new UTF32Encoding(bigEndian: true, byteOrderMark: true);
        }

        if (bytes.StartsWith<byte>([0xFF, 0xFE]))
        {
            preamble = 2;
            return Encoding.Unicode;
        }

        if (bytes.StartsWith<byte>([0xFE, 0xFF]))
        {
            preamble = 2;
            return Encoding.BigEndianUnicode;
        }

        preamble = 0;
        return SnapshotSession.Utf8NoBom;
    }
}
