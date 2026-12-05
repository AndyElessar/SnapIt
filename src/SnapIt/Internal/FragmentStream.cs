namespace SnapIt.Internal;

/// <summary>
/// Reads asynchronously produced byte fragments as a stream, so they use the stream path of binary
/// snapshots (design.md §6.4).
/// </summary>
internal sealed class FragmentStream(IAsyncEnumerable<ReadOnlyMemory<byte>> fragments) : ReadOnlyAsyncStream
{
    private IAsyncEnumerator<ReadOnlyMemory<byte>>? _enumerator;
    private ReadOnlyMemory<byte> _current;   // What is left of the current fragment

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
}
