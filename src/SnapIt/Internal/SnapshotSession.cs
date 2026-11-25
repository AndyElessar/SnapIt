using System.Text;

namespace SnapIt.Internal;

/// <summary>
/// One snapshot comparison: content is written in chunks, saved to the received file, and compared
/// with the expected file at the same time (design.md §8).
/// </summary>
internal sealed class SnapshotSession : IDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Under the test output directory (bin/...), so <c>dotnet clean</c> removes leftovers.</summary>
    private static readonly string TempDirectory = Path.Combine(AppContext.BaseDirectory, "snapit");

    private readonly SnapshotTarget _target;
    private readonly string _tempPath;   // Content is written here, then moved to the received path
    private readonly StreamWriter _received;
    private readonly NormalizedReader? _expected;
    private bool _finished;              // The temp file was moved or deleted by Complete/Abort

    private bool _pendingCR;      // Last char was \r; the next char decides whether it is \r\n
    private bool _heldNewline;    // A \n held back so the final newline can be ignored
    private bool _mismatch;
    private long _line = 1;
    private long _column = 1;
    private bool _disposed;

    private SnapshotSession(SnapshotTarget target)
    {
        _target = target;

        // A unique temp file per session in the build output: tests that run at the same time never
        // share an open file, and a killed test process leaves nothing next to the source code
        Directory.CreateDirectory(TempDirectory);
        _tempPath = Path.Combine(TempDirectory, $"{Guid.NewGuid():N}.tmp");
        _received = new StreamWriter(_tempPath, append: false, Utf8NoBom);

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

        SnapshotNameRegistry.Register(target);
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
        CloseFiles();
        _finished = true;

        if (hasExpected && !_mismatch)
        {
            // Also removes a received file left by an earlier failed run
            File.Delete(_tempPath);
            File.Delete(_target.ReceivedPath);
            return;
        }

        MoveToReceived();
        throw new SnapshotMismatchException(BuildMessage(hasExpected), _target.ExpectedPath, _target.ReceivedPath);
    }

    /// <summary>Stops without a result: neither the content written so far nor an older received file is kept.</summary>
    public void Abort()
    {
        CloseFiles();
        _finished = true;
        File.Delete(_tempPath);
        File.Delete(_target.ReceivedPath);
    }

    /// <summary>
    /// Replaces the received file. On Windows, replacing a file that another run of the same snapshot
    /// is replacing at the same moment can fail for a short time, so it is retried.
    /// </summary>
    private void MoveToReceived()
    {
        const int Attempts = 20;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(_tempPath, _target.ReceivedPath, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < Attempts)
            {
                Thread.Sleep(10 * attempt);
            }
            catch
            {
                File.Delete(_tempPath);
                throw;
            }
        }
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
        StringBuilder sb = new();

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

    /// <summary>Closes the files; an unfinished session (for example after an exception) leaves no temp file.</summary>
    public void Dispose()
    {
        CloseFiles();
        if (!_finished)
        {
            _finished = true;
            File.Delete(_tempPath);
        }
    }

    private void CloseFiles()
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
