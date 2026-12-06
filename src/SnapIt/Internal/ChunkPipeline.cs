namespace SnapIt.Internal;

/// <summary>One string-marker <c>From</c>/<c>To</c> step (design.md §6.1).</summary>
internal sealed record MarkerFilter(bool IsFrom, string Marker)
{
    /// <summary>The error for a marker that was never found; the same for every path.</summary>
    public static string NotFound(bool isFrom, string marker) =>
        $"{(isFrom ? "From" : "To")}: the marker \"{marker}\" was not found";
}

/// <summary>
/// Streams string-marker <c>From</c>/<c>To</c> over chunks and writes what is kept to the
/// session. Each marker is a stage that sees the output of the stages before it. Markers are kept in
/// the output (both ends inclusive). A marker can span chunks: each stage remembers the last
/// (marker length − 1) chars it has seen.
/// </summary>
internal sealed class ChunkPipeline
{
    private readonly MarkerStage[] _stages;
    private readonly SnapshotSession _session;

    public ChunkPipeline(IEnumerable<MarkerFilter> markers, SnapshotSession session)
    {
        _stages = [.. markers.Select(m => new MarkerStage(m))];
        _session = session;
    }

    /// <summary>
    /// True once a To marker has been found and every stage before it has found its marker: no later
    /// chunk can be kept, so reading can stop. A stage before it that still searches needs the rest
    /// of the content, as in <c>To("c").To("b")</c>, where "b" comes first.
    /// </summary>
    public bool IsFinished
    {
        get
        {
            foreach (MarkerStage stage in _stages)
            {
                if (!stage.Found)
                {
                    return false;
                }

                if (!stage.Step.IsFrom)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public void Write(ReadOnlySpan<char> chunk) => Write(0, chunk);

    /// <summary>Returns an error for the first marker that was never found; null when all were.</summary>
    public string? GetError()
    {
        MarkerStage? missing = _stages.FirstOrDefault(s => !s.Found);
        return missing is null ? null : MarkerFilter.NotFound(missing.Step.IsFrom, missing.Step.Marker);
    }

    private void Write(int index, ReadOnlySpan<char> chunk)
    {
        if (chunk.IsEmpty)
        {
            return;
        }

        if (index == _stages.Length)
        {
            _session.Write(chunk);
            return;
        }

        MarkerStage stage = _stages[index];
        if (stage.Step.IsFrom)
        {
            WriteFrom(index, stage, chunk);
        }
        else
        {
            WriteTo(index, stage, chunk);
        }
    }

    /// <summary>Drops everything before the marker, then passes everything on.</summary>
    private void WriteFrom(int index, MarkerStage stage, ReadOnlySpan<char> chunk)
    {
        if (stage.Found)
        {
            Write(index + 1, chunk);
            return;
        }

        if (!stage.TryFind(chunk, out int start))
        {
            stage.Remember(chunk);
            return;
        }

        stage.Found = true;
        if (start < 0)
        {
            // The marker starts in the remembered tail of earlier chunks
            Write(index + 1, stage.Tail(-start));
            Write(index + 1, chunk);
        }
        else
        {
            Write(index + 1, chunk[start..]);
        }
    }

    /// <summary>Passes everything on up to the end of the marker, then drops the rest.</summary>
    private void WriteTo(int index, MarkerStage stage, ReadOnlySpan<char> chunk)
    {
        if (stage.Found)
        {
            return;
        }

        if (!stage.TryFind(chunk, out int start))
        {
            // Passed on right away: if the marker starts here, these chars are kept anyway
            Write(index + 1, chunk);
            stage.Remember(chunk);
            return;
        }

        stage.Found = true;
        Write(index + 1, chunk[..(start + stage.Step.Marker.Length)]);
    }

    /// <summary>The state of one marker stage.</summary>
    private sealed class MarkerStage(MarkerFilter step)
    {
        private readonly char[] _tail = new char[step.Marker.Length - 1];
        private readonly char[] _boundary = new char[2 * (step.Marker.Length - 1)];   // Tail + start of the chunk
        private int _tailLength;

        public MarkerFilter Step { get; } = step;

        public bool Found { get; set; }

        /// <summary>The last <paramref name="length"/> remembered chars.</summary>
        public ReadOnlySpan<char> Tail(int length) => _tail.AsSpan(_tailLength - length, length);

        /// <summary>
        /// Finds the first marker that ends in <paramref name="chunk"/>. <paramref name="start"/> is
        /// relative to the chunk; it is negative when the marker starts in the remembered tail.
        /// </summary>
        public bool TryFind(ReadOnlySpan<char> chunk, out int start)
        {
            string marker = Step.Marker;
            if (_tailLength > 0)
            {
                // A marker across the boundary needs at most (marker length − 1) chars of the chunk
                int take = Math.Min(chunk.Length, marker.Length - 1);
                Span<char> boundary = _boundary.AsSpan(0, _tailLength + take);
                _tail.AsSpan(0, _tailLength).CopyTo(boundary);
                chunk[..take].CopyTo(boundary[_tailLength..]);

                int found = boundary.IndexOf(marker);
                if (found >= 0 && found < _tailLength)
                {
                    start = found - _tailLength;
                    return true;
                }
            }

            start = chunk.IndexOf(marker);
            return start >= 0;
        }

        /// <summary>Keeps the last (marker length − 1) chars seen so far, across chunks.</summary>
        public void Remember(ReadOnlySpan<char> chunk)
        {
            int capacity = _tail.Length;
            if (chunk.Length >= capacity)
            {
                chunk[^capacity..].CopyTo(_tail);
                _tailLength = capacity;
                return;
            }

            int keep = Math.Min(_tailLength, capacity - chunk.Length);
            _tail.AsSpan(_tailLength - keep, keep).CopyTo(_tail);
            chunk.CopyTo(_tail.AsSpan(keep));
            _tailLength = keep + chunk.Length;
        }
    }
}
