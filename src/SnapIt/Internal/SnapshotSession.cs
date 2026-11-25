using System.Text;

namespace SnapIt.Internal;

/// <summary>
/// One snapshot comparison: content is written in chunks, saved to the received file, and compared
/// with the expected file at the same time (design.md §8).
/// </summary>
internal sealed class SnapshotSession : IDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly SnapshotTarget _target;
    private readonly StreamWriter _received;
    private readonly NormalizedReader? _expected;

    private bool _pendingCR;      // Last char was \r; the next char decides whether it is \r\n
    private bool _heldNewline;    // A \n held back so the final newline can be ignored
    private bool _mismatch;
    private long _line = 1;
    private long _column = 1;
    private bool _disposed;

    private SnapshotSession(SnapshotTarget target)
    {
        _target = target;
        _received = new StreamWriter(target.ReceivedPath, append: false, Utf8NoBom);

        if (File.Exists(target.ExpectedPath))
        {
            _expected = new NormalizedReader(
                new StreamReader(target.ExpectedPath, Utf8NoBom, detectEncodingFromByteOrderMarks: true));
        }
    }

    public static SnapshotSession Open(SnapshotTarget target)
    {
        if (!Directory.Exists(target.RootDirectory))
        {
            throw new SnapshotConfigurationException(
                $"Snapshot directory not found: {target.RootDirectory}{Environment.NewLine}" +
                "Snapshot tests must run where the test source code exists.");
        }

        Directory.CreateDirectory(target.Directory);
        return new SnapshotSession(target);
    }

    /// <summary>Writes one chunk of content.</summary>
    public void Write(ReadOnlySpan<char> chunk)
    {
        foreach (char c in chunk)
        {
            if (_pendingCR)
            {
                _pendingCR = false;
                Emit('\n');
                if (c == '\n')
                {
                    continue;
                }
            }

            if (c == '\r')
            {
                _pendingCR = true;
                continue;
            }

            Emit(c);
        }
    }

    /// <summary>
    /// Finishes writing and decides the result. Throws <see cref="SnapshotMismatchException"/> when
    /// the content does not match or the expected file is missing.
    /// </summary>
    public void Complete()
    {
        if (_pendingCR)
        {
            _pendingCR = false;
            Emit('\n');
        }

        // Drop the held final newline, then make sure the expected file has no content left
        if (_expected is not null && !_mismatch && _expected.Read() != -1)
        {
            _mismatch = true;
        }

        bool hasExpected = _expected is not null;
        Dispose();

        if (hasExpected && !_mismatch)
        {
            File.Delete(_target.ReceivedPath);
            return;
        }

        throw new SnapshotMismatchException(BuildMessage(hasExpected), _target.ExpectedPath, _target.ReceivedPath);
    }

    /// <summary>Stops without a result and deletes the received file written so far.</summary>
    public void Abort()
    {
        Dispose();
        File.Delete(_target.ReceivedPath);
    }

    private void Emit(char c)
    {
        _received.Write(c);

        if (_heldNewline)
        {
            _heldNewline = false;
            Compare('\n');
        }

        if (c == '\n')
        {
            _heldNewline = true;
            return;
        }

        Compare(c);
    }

    private void Compare(char c)
    {
        if (_expected is null || _mismatch)
        {
            return;
        }

        if (_expected.Read() != c)
        {
            _mismatch = true;
            return;
        }

        if (c == '\n')
        {
            _line++;
            _column = 1;
        }
        else
        {
            _column++;
        }
    }

    private string BuildMessage(bool hasExpected)
    {
        var sb = new StringBuilder();

        sb.AppendLine(hasExpected
            ? $"Snapshot mismatch: {_target.Name}"
            : $"Snapshot expected file not found: {_target.Name}");
        sb.AppendLine($"  expected: {_target.ExpectedPath}");
        sb.AppendLine($"  received: {_target.ReceivedPath}");

        if (hasExpected)
        {
            sb.AppendLine($"  first difference at line {_line}, column {_column}");
        }
        else
        {
            sb.AppendLine("  rename the received file to expected to accept it.");
        }

        sb.Append($"Run `snapit diff \"{_target.ReceivedPath}\"` to see the full diff.");
        return sb.ToString();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _received.Dispose();
        _expected?.Dispose();
    }
}
