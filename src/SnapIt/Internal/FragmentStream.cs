namespace SnapIt.Internal;

/// <summary>
/// Reads asynchronously produced byte fragments as a stream, so they use the stream path of binary
/// snapshots (design.md §6.4). Only <see cref="ReadAsync(Memory{byte}, CancellationToken)"/> and
/// <see cref="DisposeAsync"/> are supported, which is all that path calls.
/// </summary>
internal sealed class FragmentStream(IAsyncEnumerable<ReadOnlyMemory<byte>> fragments) : Stream
{
    private IAsyncEnumerator<ReadOnlyMemory<byte>>? _enumerator;
    private ReadOnlyMemory<byte> _current;   // What is left of the current fragment

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>The source starts at the first read and gets the token of that read.</summary>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        _enumerator ??= fragments.GetAsyncEnumerator(cancellationToken);
        while (_current.IsEmpty)
        {
            if (!await _enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                return 0;
            }

            _current = _enumerator.Current;
        }

        int count = Math.Min(buffer.Length, _current.Length);
        _current[..count].CopyTo(buffer);
        _current = _current[count..];
        return count;
    }

    public override async ValueTask DisposeAsync()
    {
        if (_enumerator is not null)
        {
            await _enumerator.DisposeAsync().ConfigureAwait(false);
        }

        await base.DisposeAsync().ConfigureAwait(false);
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
