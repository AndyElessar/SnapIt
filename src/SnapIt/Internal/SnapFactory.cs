using System.Buffers;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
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

    public static WholeSnap Create(ReadOnlySpan<byte> utf8, SnapshotTarget target) =>
        new(new Utf8FragmentDecoder().Decode(utf8, flush: true).Span, target);

    /// <summary>Decodes all segments in one call; a leading byte order mark (U+FEFF) is dropped.</summary>
    public static WholeSnap Create(ReadOnlySequence<byte> utf8, SnapshotTarget target)
    {
        string text = Encoding.UTF8.GetString(utf8);
        return new(text.StartsWith('﻿') ? text.AsSpan(1) : text, target);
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
        StringBuilder sb = new();
        foreach (ReadOnlyMemory<byte> fragment in utf8Fragments)
        {
            sb.Append(decoder.Decode(fragment.Span).Span);
        }

        sb.Append(decoder.Decode([], flush: true).Span);
        return new(sb.ToString(), target);
    }

    public static WholeSnap Create(ref InvariantInterpolatedStringHandler value, SnapshotTarget target) =>
        new(value.ToStringAndClear(), target);

    /// <summary>Calls ToString with the invariant culture, so nested formatting is invariant too (design.md §5.3).</summary>
    public static WholeSnap Create(object? value, SnapshotTarget target)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            return new(value?.ToString() ?? "null", target);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    public static WholeSnap Create<T>(T value, JsonTypeInfo<T> typeInfo, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        // Readable snapshots: keep non-ASCII text as is, unless the context sets its own encoder
        JavaScriptEncoder encoder = typeInfo.Options.Encoder ?? JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        return new(WriteIndented(encoder, writer => JsonSerializer.Serialize(writer, value, typeInfo)), target);
    }

    /// <summary>
    /// Reads one JSON value from a copy of the reader, as <see cref="JsonDocument.ParseValue"/> does,
    /// and writes it indented (design.md §5.1). Invalid JSON throws <see cref="JsonException"/>.
    /// </summary>
    public static WholeSnap Create(Utf8JsonReader reader, SnapshotTarget target)
    {
        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        return new(WriteIndented(JavaScriptEncoder.UnsafeRelaxedJsonEscaping, document.RootElement.WriteTo), target);
    }

    /// <summary>Runs the writer at once, with the invariant culture (design.md §5.4).</summary>
    public static WholeSnap Create<T>(T value, SnapWriter<T> writer, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(writer);

        using StringWriter text = new(CultureInfo.InvariantCulture);
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            writer(text, value);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        return new(text.ToString(), target);
    }

    private static string WriteIndented(JavaScriptEncoder encoder, Action<Utf8JsonWriter> write)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true, Encoder = encoder }))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    public static LineSnap CreateLines(IEnumerable<string> lines, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(lines);

        // Each element is one line: joined with \n and split on \n again
        return new(string.Join('\n', lines), target, LineSeparator, [], null);
    }

    // Binary inputs (design.md §6.4)

    public static BinarySnap CreateBinary(ReadOnlySpan<byte> bytes, SnapshotTarget target) =>
        new(bytes, target with { IsBinary = true });

    public static BinarySnap CreateBinary(ReadOnlySequence<byte> bytes, SnapshotTarget target) =>
        new(bytes.ToArray(), target with { IsBinary = true });

    /// <summary>Runs the writer at once.</summary>
    public static BinarySnap CreateBinary<T>(T value, SnapBinaryWriter<T> writer, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(writer);

        ArrayBufferWriter<byte> buffer = new();
        writer(buffer, value);
        return new(buffer.WrittenSpan, target with { IsBinary = true });
    }

    /// <summary>Reads the stream when the snapshot runs and disposes it.</summary>
    public static AsyncBinarySnap CreateBinary(Stream stream, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new(new AsyncBinaryState(stream, target with { IsBinary = true }, CancellationToken.None));
    }

    // Asynchronous sources (design.md §5): read when the snapshot runs

    // Each fragment is one chunk; the buffer size does not split or join fragments.

    public static AsyncWholeSnap Create(IAsyncEnumerable<string> fragments, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        return Async((_, ct) => ReadStrings(fragments, ct), target);
    }

    public static AsyncWholeSnap Create(IAsyncEnumerable<ReadOnlyMemory<char>> fragments, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        return Async((_, ct) => ReadChars(fragments, ct), target);
    }

    public static AsyncWholeSnap Create(IAsyncEnumerable<ReadOnlyMemory<byte>> utf8Fragments, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(utf8Fragments);
        return Async((_, ct) => DecodeUtf8(utf8Fragments, ct), target);
    }

    /// <summary>Reads the stream as UTF-8 (a byte order mark selects its encoding) and disposes it.</summary>
    public static AsyncWholeSnap Create(Stream utf8, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        return Async((size, ct) => ReadText(new StreamReader(utf8, Encoding.UTF8, detectEncodingFromByteOrderMarks: true), size, ct), target);
    }

    /// <summary>Reads the pipe the same way as a stream (design.md §5.2) and completes it.</summary>
    public static AsyncWholeSnap Create(PipeReader utf8, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        return Create(utf8.AsStream(), target);
    }

    /// <summary>Reads the reader to the end and disposes it.</summary>
    public static AsyncWholeSnap Create(TextReader reader, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return Async((size, ct) => ReadText(reader, size, ct), target);
    }

    /// <summary>Each element is one line, as in the synchronous <see cref="CreateLines(IEnumerable{string}, SnapshotTarget)"/>.</summary>
    public static AsyncLineSnap CreateLines(IAsyncEnumerable<string> lines, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return new(new AsyncSnapState((_, ct) => JoinLines(lines, ct), target) with { Separators = LineSeparator });
    }

    private static AsyncWholeSnap Async(ChunkSource source, SnapshotTarget target) => new(new AsyncSnapState(source, target));

    /// <summary>The elements with \n between them, split on \n again by line mode.</summary>
    private static async IAsyncEnumerable<ReadOnlyMemory<char>> JoinLines(
        IAsyncEnumerable<string> lines, [EnumeratorCancellation] CancellationToken ct)
    {
        bool first = true;
        await foreach (string line in lines.WithCancellation(ct).ConfigureAwait(false))
        {
            if (!first)
            {
                yield return "\n".AsMemory();
            }

            yield return line.AsMemory();
            first = false;
        }
    }

    private static async IAsyncEnumerable<ReadOnlyMemory<char>> ReadStrings(
        IAsyncEnumerable<string> fragments, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (string fragment in fragments.WithCancellation(ct).ConfigureAwait(false))
        {
            yield return fragment.AsMemory();
        }
    }

    private static async IAsyncEnumerable<ReadOnlyMemory<char>> ReadChars(
        IAsyncEnumerable<ReadOnlyMemory<char>> fragments, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (ReadOnlyMemory<char> fragment in fragments.WithCancellation(ct).ConfigureAwait(false))
        {
            yield return fragment;
        }
    }

    private static async IAsyncEnumerable<ReadOnlyMemory<char>> DecodeUtf8(
        IAsyncEnumerable<ReadOnlyMemory<byte>> fragments, [EnumeratorCancellation] CancellationToken ct)
    {
        Utf8FragmentDecoder decoder = new();
        await foreach (ReadOnlyMemory<byte> fragment in fragments.WithCancellation(ct).ConfigureAwait(false))
        {
            yield return decoder.Decode(fragment.Span);
        }

        yield return decoder.Decode([], flush: true);
    }

    /// <summary>Reads into a pooled buffer of <paramref name="bufferSize"/> chars, then disposes the reader.</summary>
    private static async IAsyncEnumerable<ReadOnlyMemory<char>> ReadText(
        TextReader reader, int bufferSize, [EnumeratorCancellation] CancellationToken ct)
    {
        char[] buffer = ArrayPool<char>.Shared.Rent(bufferSize);
        try
        {
            using (reader)
            {
                int read;
                while ((read = await reader.ReadAsync(buffer.AsMemory(0, bufferSize), ct).ConfigureAwait(false)) > 0)
                {
                    yield return buffer.AsMemory(0, read);
                }
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }
}
