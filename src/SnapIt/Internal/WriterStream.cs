using System.IO.Pipelines;

namespace SnapIt.Internal;

/// <summary>
/// Reads what an asynchronous writer writes, while it writes (design.md §5.4). The two sides are
/// connected with a <see cref="Pipe"/>: the writer waits when the reader is behind, so memory stays
/// bounded.
/// </summary>
/// <param name="write">Runs the user's writer on the stream it gets.</param>
internal sealed class WriterStream(Func<Stream, CancellationToken, Task> write) : ReadOnlyAsyncStream
{
    private Stream? _reader;
    private Task? _writing;

    /// <summary>The writer starts at the first read and gets the token of that read.</summary>
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_reader is null)
        {
            Pipe pipe = new();
            _reader = pipe.Reader.AsStream();

            // On another thread: a writer that only writes synchronously would block this one,
            // which has to read
            _writing = Task.Run(() => RunWriterAsync(pipe.Writer, cancellationToken), CancellationToken.None);
        }

        return _reader.ReadAsync(buffer, cancellationToken);
    }

    /// <summary>
    /// Completes the pipe when the writer ends. An exception of the writer goes to the reader, which
    /// throws it from its next read.
    /// </summary>
    private async Task RunWriterAsync(PipeWriter pipe, CancellationToken cancellationToken)
    {
        Exception? error = null;
        try
        {
            await write(pipe.AsStream(leaveOpen: true), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            error = ex;
            throw;
        }
        finally
        {
            await pipe.CompleteAsync(error).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Stops reading and waits for the writer. After this, the pipe drops what the writer still
    /// writes, so a writer that was stopped early (a <c>To</c> marker) runs to its end.
    /// </summary>
    public override async ValueTask DisposeAsync()
    {
        if (_reader is not null)
        {
            await _reader.DisposeAsync().ConfigureAwait(false);
            await _writing!.ConfigureAwait(false);
        }

        await base.DisposeAsync().ConfigureAwait(false);
    }
}
