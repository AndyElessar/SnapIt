using System.Collections.Immutable;
using System.ComponentModel;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace SnapIt.Internal;

/// <summary>
/// Creates snapshot builders for intercepted <c>Snap(...)</c> calls. There is one overload per
/// <see cref="Snapshot"/> overload, with the same parameter types plus the target.
/// </summary>
/// <remarks>Used by generated code. Not intended to be called by users directly.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class SnapFactory
{
    /// <summary>The only separator of <see cref="CreateLines"/>, shared by every call.</summary>
    private static readonly ImmutableArray<string> LineSeparator = ["\n"];

    // Synchronous sources (design.md §5)

    public static WholeSnap Create(string value, SnapshotTarget target) => new(value.AsSpan(), target);

    public static WholeSnap Create(ReadOnlySpan<char> value, SnapshotTarget target) => new(value, target);

    public static WholeSnap Create(ReadOnlySpan<byte> utf8, SnapshotTarget target)
    {
        Utf8FragmentDecoder decoder = new();
        decoder.Append(utf8);
        return new(decoder.Finish(), target);
    }

    public static WholeSnap Create(IEnumerable<string> fragments, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        return new(string.Concat(fragments), target);
    }

    public static WholeSnap Create(IEnumerable<ReadOnlyMemory<char>> fragments, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        StringBuilder sb = new();
        foreach (ReadOnlyMemory<char> fragment in fragments)
        {
            sb.Append(fragment.Span);
        }

        return new(sb.ToString(), target);
    }

    public static WholeSnap Create(IEnumerable<ReadOnlyMemory<byte>> utf8Fragments, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(utf8Fragments);
        Utf8FragmentDecoder decoder = new();
        foreach (ReadOnlyMemory<byte> fragment in utf8Fragments)
        {
            decoder.Append(fragment.Span);
        }

        return new(decoder.Finish(), target);
    }

    public static WholeSnap Create(object? value, SnapshotTarget target) => new(value?.ToString() ?? "null", target);

    public static WholeSnap Create<T>(T value, JsonTypeInfo<T> typeInfo, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        JsonWriterOptions options = new()
        {
            Indented = true,
            // Readable snapshots: keep non-ASCII text as is, unless the context sets its own encoder
            Encoder = typeInfo.Options.Encoder ?? JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, options))
        {
            JsonSerializer.Serialize(writer, value, typeInfo);
        }

        return new(Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length), target);
    }

    public static LineSnap CreateLines(IEnumerable<string> lines, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(lines);

        // Each element is one line: joined with \n and split on \n again
        return new(string.Join('\n', lines), target, LineSeparator, [], null);
    }

    // Asynchronous sources (design.md §5): read when the snapshot runs

    public static AsyncWholeSnap Create(IAsyncEnumerable<string> fragments, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        return new(new AsyncSnapState(async ct =>
        {
            StringBuilder sb = new();
            await foreach (string fragment in fragments.WithCancellation(ct))
            {
                sb.Append(fragment);
            }

            return sb.ToString();
        }, target));
    }

    public static AsyncWholeSnap Create(IAsyncEnumerable<ReadOnlyMemory<char>> fragments, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        return new(new AsyncSnapState(async ct =>
        {
            StringBuilder sb = new();
            await foreach (ReadOnlyMemory<char> fragment in fragments.WithCancellation(ct))
            {
                sb.Append(fragment.Span);
            }

            return sb.ToString();
        }, target));
    }

    public static AsyncWholeSnap Create(IAsyncEnumerable<ReadOnlyMemory<byte>> utf8Fragments, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(utf8Fragments);
        return new(new AsyncSnapState(async ct =>
        {
            Utf8FragmentDecoder decoder = new();
            await foreach (ReadOnlyMemory<byte> fragment in utf8Fragments.WithCancellation(ct))
            {
                decoder.Append(fragment.Span);
            }

            return decoder.Finish();
        }, target));
    }

    /// <summary>Reads the stream as UTF-8 (a byte order mark selects its encoding) and disposes it.</summary>
    public static AsyncWholeSnap Create(Stream utf8, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        return new(new AsyncSnapState(async ct =>
        {
            using StreamReader reader = new(utf8, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        }, target));
    }

    /// <summary>Reads the reader to the end and disposes it.</summary>
    public static AsyncWholeSnap Create(TextReader reader, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return new(new AsyncSnapState(async ct =>
        {
            using (reader)
            {
                return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
            }
        }, target));
    }
}
