using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SnapIt.Internal;

/// <summary>
/// Compares bytes with the expected file, without any normalization (design.md §6.4, §8). The
/// expected file is read block by block into a pooled buffer, and a match creates no file. Content
/// in memory and a stream give the same result, message and received file.
/// </summary>
internal static class BinaryComparison
{
    private const int BufferSize = 64 * 1024;

    /// <summary>Compares content that is in memory; call <see cref="SnapshotSession.Prepare"/> first.</summary>
    public static void Run(SnapshotTarget target, ReadOnlySpan<byte> content)
    {
        using SafeFileHandle? expected = OpenExpected(target);
        if (expected is null)
        {
            Fail(target, content, expectedLength: null, offset: 0);
            return;
        }

        // Block by block, so the expected file is never in memory as a whole
        long expectedLength = RandomAccess.GetLength(expected);
        int same = 0;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            while (same < content.Length)
            {
                ReadOnlySpan<byte> block = content.Slice(same, Math.Min(BufferSize, content.Length - same));
                int sameInBlock = CommonPrefixLength(expected, same, block, buffer);
                same += sameInBlock;
                if (sameInBlock < block.Length)
                {
                    break;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        if (same == content.Length && expectedLength == content.Length)
        {
            ReceivedFiles.Delete(target);   // Left by an earlier failed run
            return;
        }

        expected.Dispose();   // Accepting replaces the expected file, which must not be open
        Fail(target, content, expectedLength, same);
    }

    /// <summary>
    /// Reads the stream to the end, comparing each block with the expected file, and disposes it.
    /// The received file is started at the first difference (design.md §8).
    /// </summary>
    public static async Task RunAsync(SnapshotTarget target, Stream source, CancellationToken ct)
    {
        bool prepared = false;
        string? tempPath = null;
        FileStream? received = null;    // Null while everything matches
        SafeFileHandle? expected = null;
        long length = 0;
        long difference = -1;   // Offset of the first different byte
        long? expectedLength = null;

        byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        byte[] expectedBuffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            await using ConfiguredAsyncDisposable sourceScope = source.ConfigureAwait(false);
            SnapshotSession.Prepare(target);
            prepared = true;

            expected = OpenExpected(target);
            if (expected is null)
            {
                // Nothing to compare with: all content goes to the received file
                tempPath = SnapshotSession.NewTempPath();
                received = File.Create(tempPath);
            }
            else
            {
                expectedLength = RandomAccess.GetLength(expected);
            }

            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, BufferSize), ct).ConfigureAwait(false)) > 0)
            {
                if (received is null)
                {
                    int same = CommonPrefixLength(expected!, length, buffer.AsSpan(0, read), expectedBuffer);
                    if (same < read)
                    {
                        difference = length + same;
                        tempPath = SnapshotSession.NewTempPath();
                        received = File.Create(tempPath);
                        CopyStart(expected!, length, received, expectedBuffer);
                    }
                }

                received?.Write(buffer, 0, read);
                length += read;
            }

            // The content is the start of a longer expected file
            if (received is null && expectedLength > length)
            {
                difference = length;
                tempPath = SnapshotSession.NewTempPath();
                received = File.Create(tempPath);
                CopyStart(expected!, length, received, expectedBuffer);
            }
        }
        catch
        {
            // Reading failed or was cancelled: the received file would be incomplete
            received?.Dispose();
            if (tempPath is not null)
            {
                File.Delete(tempPath);
            }

            if (prepared)
            {
                ReceivedFiles.Delete(target);
            }

            throw;
        }
        finally
        {
            received?.Dispose();
            expected?.Dispose();
            ArrayPool<byte>.Shared.Return(buffer);
            ArrayPool<byte>.Shared.Return(expectedBuffer);
        }

        if (tempPath is null)
        {
            ReceivedFiles.Delete(target);   // A match; removes a received file left by an earlier failed run
            return;
        }

        if (SnapshotSession.TryAccept(tempPath, target))
        {
            return;
        }

        SnapshotSession.MoveToReceived(tempPath, target);
        throw Mismatch(target, length, expectedLength, difference);
    }

    private static SafeFileHandle? OpenExpected(SnapshotTarget target) =>
        ExpectedFile.Open(target.ExpectedPath, static path => File.OpenHandle(path));

    /// <summary>
    /// How many bytes of <paramref name="content"/> are the same as the file at <paramref name="offset"/>.
    /// A file that ends earlier gives a shorter result.
    /// </summary>
    private static int CommonPrefixLength(SafeFileHandle file, long offset, ReadOnlySpan<byte> content, byte[] buffer) =>
        content.CommonPrefixLength(buffer.AsSpan(0, ReadAt(file, offset, buffer.AsSpan(0, content.Length))));

    /// <summary>Copies the first <paramref name="count"/> bytes of the expected file: the content that matched.</summary>
    private static void CopyStart(SafeFileHandle expected, long count, FileStream received, byte[] buffer)
    {
        for (long offset = 0; offset < count;)
        {
            int read = ReadAt(expected, offset, buffer.AsSpan(0, (int)Math.Min(BufferSize, count - offset)));
            if (read == 0)
            {
                break;   // The expected file was changed while it was compared
            }

            received.Write(buffer, 0, read);
            offset += read;
        }
    }

    /// <summary>Fills <paramref name="destination"/> from the file; returns less only at the end of the file.</summary>
    private static int ReadAt(SafeFileHandle file, long offset, Span<byte> destination)
    {
        int total = 0;
        while (total < destination.Length)
        {
            int read = RandomAccess.Read(file, destination[total..], offset + total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    /// <summary>
    /// Writes the received file (through a temp file, design.md §8) and throws the failure. Returns
    /// without one when this run accepts snapshots.
    /// </summary>
    private static void Fail(SnapshotTarget target, ReadOnlySpan<byte> received, long? expectedLength, long offset)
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

        if (SnapshotSession.TryAccept(tempPath, target))
        {
            return;
        }

        SnapshotSession.MoveToReceived(tempPath, target);
        throw Mismatch(target, received.Length, expectedLength, offset);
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
        }
        else
        {
            sb.AppendLine($"Snapshot mismatch: {target.Name}");
            sb.AppendLine($"  expected: {target.ExpectedPath} ({expectedLength} bytes)");
            sb.AppendLine($"  received: {target.ReceivedPath} ({receivedLength} bytes)");
            sb.AppendLine($"  first difference at offset 0x{offset:X}");
        }

        sb.Append(SnapshotSession.NextStep(target, hasExpected: expectedLength is not null));
        return new SnapshotMismatchException(sb.ToString(), target.ExpectedPath, target.ReceivedPath);
    }
}
