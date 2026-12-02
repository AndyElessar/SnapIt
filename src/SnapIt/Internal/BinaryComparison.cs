using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;

namespace SnapIt.Internal;

/// <summary>
/// Compares bytes with the expected file, without any normalization (design.md §6.4, §8). Content in
/// memory creates no file on a match; a stream is compared while its received file is written. Both
/// give the same result, message and received file.
/// </summary>
internal static class BinaryComparison
{
    private const int BufferSize = 4096;

    /// <summary>Compares content that is in memory; call <see cref="SnapshotSession.Prepare"/> first.</summary>
    public static void Run(SnapshotTarget target, ReadOnlySpan<byte> content)
    {
        if (!File.Exists(target.ExpectedPath))
        {
            throw Fail(target, content, expectedLength: null, offset: 0);
        }

        ReadOnlySpan<byte> expected = File.ReadAllBytes(target.ExpectedPath);
        if (content.SequenceEqual(expected))
        {
            File.Delete(target.ReceivedPath);   // Left by an earlier failed run
            return;
        }

        throw Fail(target, content, expected.Length, content.CommonPrefixLength(expected));
    }

    /// <summary>Reads the stream to the end, comparing each block with the expected file, and disposes it.</summary>
    public static async Task RunAsync(SnapshotTarget target, Stream source, CancellationToken ct)
    {
        string? tempPath = null;
        long length = 0;
        long difference = -1;   // Offset of the first different byte
        long? expectedLength = null;

        byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        byte[] expectedBuffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            await using ConfiguredAsyncDisposable sourceScope = source.ConfigureAwait(false);
            SnapshotSession.Prepare(target);
            tempPath = SnapshotSession.NewTempPath();

            using FileStream received = File.Create(tempPath);
            using FileStream? expected = File.Exists(target.ExpectedPath) ? File.OpenRead(target.ExpectedPath) : null;
            expectedLength = expected?.Length;

            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, BufferSize), ct).ConfigureAwait(false)) > 0)
            {
                received.Write(buffer, 0, read);
                if (expected is not null && difference < 0)
                {
                    int expectedRead = expected.ReadAtLeast(expectedBuffer.AsSpan(0, read), read, throwOnEndOfStream: false);
                    int same = buffer.AsSpan(0, read).CommonPrefixLength(expectedBuffer.AsSpan(0, expectedRead));
                    if (same < read)
                    {
                        difference = length + same;
                    }
                }

                length += read;
            }

            // The content is a prefix of a longer expected file
            if (difference < 0 && expectedLength > length)
            {
                difference = length;
            }
        }
        catch
        {
            // Reading failed or was cancelled: the received file would be incomplete
            if (tempPath is not null)
            {
                File.Delete(tempPath);
                File.Delete(target.ReceivedPath);
            }

            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            ArrayPool<byte>.Shared.Return(expectedBuffer);
        }

        if (expectedLength is not null && difference < 0)
        {
            // Also removes a received file left by an earlier failed run
            File.Delete(tempPath);
            File.Delete(target.ReceivedPath);
            return;
        }

        SnapshotSession.MoveToReceived(tempPath, target);
        throw Mismatch(target, length, expectedLength, difference);
    }

    /// <summary>Writes the received file (through a temp file, design.md §8) and returns the failure.</summary>
    private static SnapshotMismatchException Fail(SnapshotTarget target, ReadOnlySpan<byte> received, long? expectedLength, long offset)
    {
        string tempPath = SnapshotSession.NewTempPath();
        try
        {
            File.WriteAllBytes(tempPath, received);
        }
        catch
        {
            File.Delete(tempPath);
            throw;
        }

        SnapshotSession.MoveToReceived(tempPath, target);
        return Mismatch(target, received.Length, expectedLength, offset);
    }

    /// <summary>The failure for a missing expected file (no expected length), or a mismatch at the given offset.</summary>
    private static SnapshotMismatchException Mismatch(SnapshotTarget target, long receivedLength, long? expectedLength, long offset)
    {
        StringBuilder sb = new();

        if (expectedLength is null)
        {
            sb.AppendLine($"Snapshot expected file not found: {target.Name}");
            sb.AppendLine($"  expected: {target.ExpectedPath}");
            sb.AppendLine($"  received: {target.ReceivedPath} ({receivedLength} bytes)");
            sb.AppendLine("  rename the received file to expected to accept it.");
        }
        else
        {
            sb.AppendLine($"Snapshot mismatch: {target.Name}");
            sb.AppendLine($"  expected: {target.ExpectedPath} ({expectedLength} bytes)");
            sb.AppendLine($"  received: {target.ReceivedPath} ({receivedLength} bytes)");
            sb.AppendLine($"  first difference at offset 0x{offset:X}");
        }

        sb.Append($"Run `snapit diff \"{target.ReceivedPath}\"` to see the full diff.");
        return new SnapshotMismatchException(sb.ToString(), target.ExpectedPath, target.ReceivedPath);
    }
}
