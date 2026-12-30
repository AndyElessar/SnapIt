using System.Collections.Concurrent;
using System.Text;

namespace SnapIt.Internal;

/// <summary>
/// One streamed snapshot comparison: content is written in chunks and compared with the expected file
/// as it comes (design.md §8). While everything matches, nothing is kept and no file is created. The
/// received file is started at the first difference: the part that matched is read again from the
/// expected file, and the rest of the content follows. Content that is already in memory uses
/// <see cref="InMemoryComparison"/>; the static members are shared by both.
/// </summary>
internal sealed class SnapshotSession : IDisposable
{
    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Under the test output directory (bin/...), so <c>dotnet clean</c> removes leftovers.</summary>
    private static readonly string TempDirectory = Path.Combine(AppContext.BaseDirectory, "snapit");

    /// <summary>Root directories that exist, so each is only checked once (design.md §8).</summary>
    private static readonly ConcurrentDictionary<string, byte> ExistingRoots = new();

    private readonly SnapshotTarget _target;
    private readonly ExpectedComparer? _expected;
    private StreamWriter? _received;   // Null while everything matches
    private string? _tempPath;         // The received content is written here, then moved to the received path
    private bool _finished;            // The temp file was moved or deleted by Complete/Abort

    private char _last;                // Last char of the content so far: \r is half of a possible \r\n
    private long _positionLeft;        // Chars of the received file before the first difference, not counted yet
    private long _line = 1;
    private long _column = 1;
    private bool _disposed;

    private SnapshotSession(SnapshotTarget target)
    {
        _target = target;
        _expected = ExpectedComparer.Open(target.ExpectedPath);
        if (_expected is null)
        {
            StartReceived();   // Nothing to compare with: all content goes to the received file
        }
    }

    public static SnapshotSession Open(SnapshotTarget target)
    {
        Prepare(target);
        return new SnapshotSession(target);
    }

    /// <summary>
    /// Checks the root directory (once per run for each root) and registers the name (design.md §8).
    /// Every comparison starts with this. The snapshot directory is created by
    /// <see cref="MoveToReceived"/>, when a file is written to it.
    /// </summary>
    public static void Prepare(SnapshotTarget target)
    {
        if (target.Directory is null)
        {
            throw NotCreatedBySnap();
        }

        string root = target.RootDirectory;
        if (!ExistingRoots.ContainsKey(root))
        {
            if (!Directory.Exists(root))
            {
                throw new SnapshotConfigurationException(
                    $"Snapshot directory not found: {root}{Environment.NewLine}" +
                    "Snapshot tests must run where the test source code exists.");
            }

            ExistingRoots.TryAdd(root, 0);
        }

        SnapshotNameRegistry.Register(target);
        SnapshotTracking.Record(target);
    }

    /// <summary>For a default-initialized builder, which has no snapshot location and no recorded settings.</summary>
    public static InvalidOperationException NotCreatedBySnap() =>
        new("This snapshot was not created by Snap(...). Do not use a default builder, for example default(WholeSnap).");

    /// <summary>
    /// A unique temp file in the build output: tests that run at the same time never share an open
    /// file, and a killed test process leaves nothing next to the source code.
    /// </summary>
    public static string NewTempPath()
    {
        Directory.CreateDirectory(TempDirectory);
        return Path.Combine(TempDirectory, $"{Guid.NewGuid():N}.tmp");
    }

    /// <summary>Writes one chunk of content.</summary>
    public void Write(ReadOnlySpan<char> chunk)
    {
        if (chunk.IsEmpty)
        {
            return;
        }

        if (_received is null)
        {
            long matched = _expected!.Matched;
            bool heldSurrogate = _expected.HoldsSurrogate;
            if (_expected.Append(chunk))
            {
                _last = chunk[^1];
                return;
            }

            StartReceived(matched, heldSurrogate);
        }

        WriteNormalized(chunk);
        _last = chunk[^1];
    }

    /// <summary>
    /// Finishes writing and decides the result. Throws <see cref="SnapshotMismatchException"/> when
    /// the content does not match or the expected file is missing.
    /// </summary>
    public void Complete()
    {
        if (_received is null)
        {
            if (_expected!.Complete())
            {
                CloseFiles();
                _finished = true;
                ReceivedFiles.Delete(_target);   // Left by an earlier failed run
                return;
            }

            // The expected file has more text: all of the content matched its start
            StartReceived(_expected.Matched, _expected.HoldsSurrogate);
        }

        bool hasExpected = _expected is not null;
        CloseFiles();
        _finished = true;

        if (TryAccept(_tempPath!, _target))
        {
            return;
        }

        SnapshotMismatchException failure = Mismatch(_target, _tempPath!, hasExpected, _line, _column);
        MoveToReceived(_tempPath!, _target);
        throw failure;
    }

    /// <summary>Stops without a result: neither the content written so far nor an older received file is kept.</summary>
    public void Abort()
    {
        CloseFiles();
        _finished = true;
        DeleteTempFile();
        ReceivedFiles.Delete(_target);
    }

    private void StartReceived()
    {
        _tempPath = NewTempPath();
        _received = new StreamWriter(_tempPath, append: false, Utf8NoBom);
    }

    /// <summary>
    /// Starts the received file at the first difference. The content before the current chunk
    /// matched, so it is the first <paramref name="matched"/> chars of the expected file, plus a
    /// newline at its end that was held back (design.md §8). Before that newline comes a high
    /// surrogate that the comparer did not count (<paramref name="heldSurrogate"/>). It is written
    /// as it is, so that it makes a pair with a low surrogate at the start of the current chunk.
    /// When a final newline followed it, it is alone, which is U+FFFD.
    /// </summary>
    private void StartReceived(long matched, bool heldSurrogate = false)
    {
        StartReceived();
        _positionLeft = _expected!.Matched;   // Includes what matched in the current chunk

        _expected.Rewind();
        while (matched > 0)
        {
            ReadOnlySpan<char> text = _expected.Read(matched);
            if (text.IsEmpty)
            {
                break;   // The expected file was changed while it was compared
            }

            Emit(text);
            matched -= text.Length;
        }

        if (heldSurrogate)
        {
            Emit([char.IsHighSurrogate(_last) ? _last : ExpectedComparer.ReplacementChar]);
        }

        if (_last is '\r' or '\n')
        {
            Emit("\n");
        }
    }

    /// <summary>Writes a chunk to the received file with \r\n and \r as \n.</summary>
    private void WriteNormalized(ReadOnlySpan<char> chunk)
    {
        if (_last == '\r' && chunk[0] == '\n')
        {
            chunk = chunk[1..];   // The second half of a \r\n that spans two chunks
        }

        while (!chunk.IsEmpty)
        {
            int cr = chunk.IndexOf('\r');
            if (cr < 0)
            {
                Emit(chunk);
                return;
            }

            Emit(chunk[..cr]);
            Emit("\n");
            chunk = chunk[(cr + 1)..];
            if (!chunk.IsEmpty && chunk[0] == '\n')
            {
                chunk = chunk[1..];
            }
        }
    }

    /// <summary>Writes normalized text to the received file, counting lines up to the first difference.</summary>
    private void Emit(ReadOnlySpan<char> text)
    {
        if (_positionLeft > 0)
        {
            ReadOnlySpan<char> before = text[..(int)Math.Min(_positionLeft, text.Length)];
            _positionLeft -= before.Length;

            int lastNewline = before.LastIndexOf('\n');
            if (lastNewline < 0)
            {
                _column += before.Length;
            }
            else
            {
                _line += before.Count('\n');
                _column = before.Length - lastNewline;
            }
        }

        _received!.Write(text);
    }

    private void DeleteTempFile()
    {
        if (_tempPath is not null)
        {
            File.Delete(_tempPath);
        }
    }

    /// <summary>
    /// Replaces the received file, creating the snapshot directory when it does not exist. On Windows,
    /// replacing a file that another run of the same snapshot is replacing at the same moment can fail
    /// for a short time, so it is retried.
    /// </summary>
    public static void MoveToReceived(string tempPath, SnapshotTarget target)
    {
        ReceivedFiles.Add(target);
        Move(tempPath, target, target.ReceivedPath);
    }

    /// <summary>
    /// When this run accepts snapshots (design.md §8): the content in the temp file becomes the
    /// expected file, and an older received file is deleted. Returns false when the run does not
    /// accept; the caller then fails as usual.
    /// </summary>
    public static bool TryAccept(string tempPath, SnapshotTarget target)
    {
        if (!SnapshotAcceptance.IsOn)
        {
            return false;
        }

        Move(tempPath, target, target.ExpectedPath);
        ReceivedFiles.Delete(target);
        return true;
    }

    private static void Move(string tempPath, SnapshotTarget target, string destination)
    {
        const int Attempts = 20;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Directory.CreateDirectory(target.Directory);
                File.Move(tempPath, destination, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < Attempts)
            {
                Thread.Sleep(10 * attempt);
            }
            catch
            {
                File.Delete(tempPath);
                throw;
            }
        }
    }

    /// <summary>
    /// The failure for a missing expected file, or a mismatch at the given position. Call it before
    /// <see cref="MoveToReceived"/>: the diff comes from the temp file, because another process can
    /// replace the received file at any moment (design.md §9).
    /// </summary>
    public static SnapshotMismatchException Mismatch(
        SnapshotTarget target, string tempPath, bool hasExpected, long line, long column)
    {
        StringBuilder sb = new();

        sb.AppendLine(hasExpected
            ? $"Snapshot mismatch: {target.Name}"
            : $"Snapshot expected file not found: {target.Name}");
        sb.AppendLine($"  expected: {target.ExpectedPath}");
        sb.AppendLine($"  received: {target.ReceivedPath}");

        if (hasExpected)
        {
            sb.AppendLine($"  first difference at line {line}, column {column}");
        }

        bool hasFullDiff = MismatchDiff.TryAppend(sb, hasExpected ? target.ExpectedPath : null, tempPath);
        sb.Append(WithCiNote(hasFullDiff
            ? $"Run `snapit accept \"{target.ReceivedPath}\"` to accept it."
            : $"Run `snapit diff \"{target.ReceivedPath}\"` to see the full diff, and `snapit accept \"{target.ReceivedPath}\"` to accept it."));
        return new SnapshotMismatchException(sb.ToString(), target.ExpectedPath, target.ReceivedPath);
    }

    /// <summary>
    /// The last line of the failure message of a binary snapshot, which has no diff: the commands
    /// to run next, for users and AI agents.
    /// </summary>
    public static string NextStep(SnapshotTarget target, bool hasExpected) =>
        WithCiNote(hasExpected
            ? $"Run `snapit diff \"{target.ReceivedPath}\"` to see the full diff."
            : $"Run `snapit diff \"{target.ReceivedPath}\"` to see the content, and `snapit accept \"{target.ReceivedPath}\"` to accept it.");

    private static string WithCiNote(string nextStep)
    {
        return SnapshotAcceptance.IsIgnoredOnCi
            ? nextStep + Environment.NewLine + "--snapit-accept and SNAPIT_ACCEPT are ignored on a CI server (CI or TF_BUILD is set)."
            : nextStep;
    }

    /// <summary>Closes the files; an unfinished session (for example after an exception) leaves no temp file.</summary>
    public void Dispose()
    {
        CloseFiles();
        if (!_finished)
        {
            _finished = true;
            DeleteTempFile();
        }
    }

    private void CloseFiles()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _received?.Dispose();
        _expected?.Dispose();
    }
}
