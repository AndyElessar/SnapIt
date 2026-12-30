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

    // Byte inputs without an encoding are UTF-8, and bytes that are not UTF-8 fail (design.md §5.5).
    // Replacement characters would hide that the content is binary or in another encoding, and
    // different bytes would give the same text.

    /// <summary>UTF-8 that throws <see cref="DecoderFallbackException"/> for bytes that are not UTF-8.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    private static InvalidDataException NotUtf8(DecoderFallbackException error)
    {
        string bytes = error.BytesUnknown is { Length: > 0 } unknown ? $" (bytes {Convert.ToHexString(unknown)})" : "";
        return new InvalidDataException(
            $"The content is not valid UTF-8{bytes}. For binary content, use SnapBinary(...). " +
            "For text in another encoding, pass the encoding: Snap(bytes, encoding).",
            error);
    }

    [OverloadResolutionPriority(1)]   // As on Snapshot.Snap
    public static WholeSnap Create(ReadOnlySpan<byte> utf8, SnapshotTarget target)
    {
        try
        {
            return Create(utf8, StrictUtf8, target);
        }
        catch (DecoderFallbackException error)
        {
            throw NotUtf8(error);
        }
    }

    public static WholeSnap Create(ReadOnlyMemory<byte> utf8, SnapshotTarget target) => Create(utf8.Span, target);

    public static WholeSnap Create(ReadOnlySequence<byte> utf8, SnapshotTarget target)
    {
        try
        {
            return Create(utf8, StrictUtf8, target);
        }
        catch (DecoderFallbackException error)
        {
            throw NotUtf8(error);
        }
    }

    // Byte inputs with an explicit encoding (design.md §5.5): its own byte order mark is dropped

    [OverloadResolutionPriority(1)]   // As on Snapshot.Snap
    public static WholeSnap Create(ReadOnlySpan<byte> bytes, Encoding encoding, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        return new(new FragmentDecoder(encoding).Decode(bytes, flush: true).Span, target);
    }

    public static WholeSnap Create(ReadOnlyMemory<byte> bytes, Encoding encoding, SnapshotTarget target) =>
        Create(bytes.Span, encoding, target);

    /// <summary>Decodes all segments in one call, so a character may span two segments.</summary>
    public static WholeSnap Create(ReadOnlySequence<byte> bytes, Encoding encoding, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        string text = encoding.GetString(bytes);
        return new(text.StartsWith(FragmentDecoder.ByteOrderMark) ? text.AsSpan(1) : text, target);
    }

    public static WholeSnap Create(IEnumerable<ReadOnlyMemory<byte>> fragments, Encoding encoding, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        ArgumentNullException.ThrowIfNull(encoding);
        FragmentDecoder decoder = new(encoding);
        StringBuilder sb = new();
        foreach (ReadOnlyMemory<byte> fragment in fragments)
        {
            sb.Append(decoder.Decode(fragment.Span).Span);
        }

        sb.Append(decoder.Decode([], flush: true).Span);
        return new(sb.ToString(), target);
    }

    public static AsyncWholeSnap Create(IAsyncEnumerable<ReadOnlyMemory<byte>> fragments, Encoding encoding, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        ArgumentNullException.ThrowIfNull(encoding);
        return Async((_, ct) => Decode(fragments, encoding, ct), target);
    }

    /// <summary>
    /// Reads the stream with the encoding and disposes it. No other encoding is detected, and a
    /// leading U+FEFF is dropped even when the encoding has no preamble.
    /// </summary>
    public static AsyncWholeSnap Create(Stream stream, Encoding encoding, SnapshotTarget target)
    {
        ThrowIfNullOrAtEnd(stream);
        ArgumentNullException.ThrowIfNull(encoding);
        return Async(
            (size, ct) => SkipByteOrderMark(ReadText(new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: false), size, ct)),
            target);
    }

    public static AsyncWholeSnap Create(PipeReader reader, Encoding encoding, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(encoding);
        return Create(reader.AsStream(), encoding, target);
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
        try
        {
            return Create(utf8Fragments, StrictUtf8, target);
        }
        catch (DecoderFallbackException error)
        {
            throw NotUtf8(error);
        }
    }

    public static WholeSnap Create(ref InvariantInterpolatedStringHandler value, SnapshotTarget target) =>
        new(value.ToStringAndClear(), target);

    /// <summary>Calls ToString with the invariant culture, so nested formatting is invariant too (design.md §5.3).</summary>
    public static WholeSnap Create(object? value, SnapshotTarget target)
    {
        using InvariantCultureScope scope = InvariantCultureScope.Enter();
        return new(value?.ToString() ?? "null", target);
    }

    /// <summary>The type, the message and the inner exceptions, without the stack trace (design.md §5.6).</summary>
    public static WholeSnap Create(Exception? exception, SnapshotTarget target)
    {
        // A Message property can format its text when it is read
        using InvariantCultureScope scope = InvariantCultureScope.Enter();
        return new(exception is null ? "null" : ExceptionText.Format(exception), target);
    }

    // JSON inputs (design.md §5.1): always indented, in .json files. Invalid JSON throws JsonException.

    /// <summary>The whole text must be one JSON value.</summary>
    public static WholeSnap CreateJson(string json, SnapJsonOptions options, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(json);
        using JsonDocument document = JsonDocument.Parse(json);
        return new(WriteIndented(document.RootElement, options), Json(target));
    }

    /// <summary>The bytes must be one JSON value. A leading byte order mark is skipped.</summary>
    [OverloadResolutionPriority(1)]   // As on Snapshot.SnapJson
    public static WholeSnap CreateJson(ReadOnlySpan<byte> utf8Json, SnapJsonOptions options, SnapshotTarget target)
    {
        ReadOnlySpan<byte> preamble = Encoding.UTF8.Preamble;
        Utf8JsonReader reader = new(utf8Json.StartsWith(preamble) ? utf8Json[preamble.Length..] : utf8Json);
        return new(WriteWholeDocument(ref reader, options), Json(target));
    }

    public static WholeSnap CreateJson(ReadOnlyMemory<byte> utf8Json, SnapJsonOptions options, SnapshotTarget target) =>
        CreateJson(utf8Json.Span, options, target);

    /// <summary>The segments must be one JSON value. A leading byte order mark is skipped, also across segments.</summary>
    public static WholeSnap CreateJson(ReadOnlySequence<byte> utf8Json, SnapJsonOptions options, SnapshotTarget target)
    {
        SequenceReader<byte> bytes = new(utf8Json);
        bytes.IsNext(Encoding.UTF8.Preamble, advancePast: true);
        Utf8JsonReader reader = new(bytes.UnreadSequence);
        return new(WriteWholeDocument(ref reader, options), Json(target));
    }

    /// <summary>Reads the one JSON value that the reader's input must be.</summary>
    private static string WriteWholeDocument(ref Utf8JsonReader reader, SnapJsonOptions options)
    {
        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        reader.Read();   // Throws when anything but white space follows the value
        return WriteIndented(document.RootElement, options);
    }

    /// <summary>
    /// Reads one JSON value from a copy of the reader, as <see cref="JsonDocument.ParseValue"/> does.
    /// What follows the value is not read.
    /// </summary>
    public static WholeSnap CreateJson(Utf8JsonReader reader, SnapJsonOptions options, SnapshotTarget target)
    {
        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        return new(WriteIndented(document.RootElement, options), Json(target));
    }

    public static WholeSnap CreateJson<T>(T value, JsonTypeInfo<T> typeInfo, SnapJsonOptions options, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        // Readable snapshots: keep non-ASCII text as is, unless the context sets its own encoder
        JavaScriptEncoder encoder = typeInfo.Options.Encoder ?? JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        if (!options.HasFlag(SnapJsonOptions.SortKeys))
        {
            return new(WriteIndented(encoder, writer => JsonSerializer.Serialize(writer, value, typeInfo)), Json(target));
        }

        // Sorting needs the whole value as a document first
        using JsonDocument document = JsonSerializer.SerializeToDocument(value, typeInfo);
        return new(WriteIndented(encoder, writer => WriteSorted(writer, document.RootElement)), Json(target));
    }

    /// <summary>
    /// Reads the whole stream when the snapshot runs and disposes it. The stream must be one JSON
    /// value; a leading byte order mark is skipped.
    /// </summary>
    public static AsyncWholeSnap CreateJson(Stream utf8Json, SnapJsonOptions options, SnapshotTarget target)
    {
        ThrowIfNullOrAtEnd(utf8Json);
        return Async((_, ct) => ReadJson(utf8Json, options, ct), Json(target));
    }

    /// <summary>Reads the pipe the same way as a stream (design.md §5.2) and completes it.</summary>
    public static AsyncWholeSnap CreateJson(PipeReader utf8Json, SnapJsonOptions options, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(utf8Json);
        return CreateJson(utf8Json.AsStream(), options, target);
    }

    private static SnapshotTarget Json(SnapshotTarget target) => target with { Format = SnapshotFormat.Json };

    private static async IAsyncEnumerable<ReadOnlyMemory<char>> ReadJson(
        Stream stream, SnapJsonOptions options, [EnumeratorCancellation] CancellationToken ct)
    {
        string json;
        await using (stream.ConfigureAwait(false))
        {
            using JsonDocument document = await JsonDocument.ParseAsync(stream, default, ct).ConfigureAwait(false);
            json = WriteIndented(document.RootElement, options);
        }

        yield return json.AsMemory();
    }

    private static string WriteIndented(JsonElement element, SnapJsonOptions options) =>
        WriteIndented(
            JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            options.HasFlag(SnapJsonOptions.SortKeys) ? writer => WriteSorted(writer, element) : element.WriteTo);

    /// <summary>
    /// Writes the properties of every object in ordinal order of their names. Array elements keep
    /// their order, and so do properties with the same name (<c>OrderBy</c> is stable).
    /// </summary>
    private static void WriteSorted(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteSorted(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in element.EnumerateArray())
                {
                    WriteSorted(writer, item);
                }

                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    /// <summary>Runs the writer at once, with the invariant culture (design.md §5.4).</summary>
    public static WholeSnap Create<T>(T value, SnapWriter<T> writer, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(writer);

        using StringWriter text = new(CultureInfo.InvariantCulture);
        using (InvariantCultureScope.Enter())
        {
            writer(text, value);
        }

        return new(text.ToString(), target);
    }

    /// <summary>
    /// Runs the writer when the snapshot runs, with the invariant culture, and reads its text while
    /// it writes (design.md §5.4). The text goes through a pipe as UTF-8, so it uses the stream path.
    /// </summary>
    public static AsyncWholeSnap Create<T>(T value, AsyncSnapWriter<T> writer, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(writer);
        return Async((size, ct) => ReadWritten(new WriterStream((stream, token) => WriteTextAsync(stream, value, writer, token)), size, ct), target);
    }

    private static async Task WriteTextAsync<T>(Stream stream, T value, AsyncSnapWriter<T> writer, CancellationToken ct)
    {
        // Flows to the continuations of the writer, and not back to the caller
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        InvariantStreamWriter text = new(stream);
        await using (text.ConfigureAwait(false))
        {
            await writer(text, value, ct).ConfigureAwait(false);
        }
    }

    /// <summary>UTF-8 without a byte order mark, with the invariant culture as its format provider.</summary>
    private sealed class InvariantStreamWriter(Stream stream) : StreamWriter(stream, Utf8NoBom)
    {
        public override IFormatProvider FormatProvider => CultureInfo.InvariantCulture;
    }

    /// <summary>Without a preamble, so the reader keeps a U+FEFF that the writer wrote, as the synchronous writer does.</summary>
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Reads the text of a writer, then waits for the writer to end.</summary>
    private static async IAsyncEnumerable<ReadOnlyMemory<char>> ReadWritten(
        WriterStream stream, int bufferSize, [EnumeratorCancellation] CancellationToken ct)
    {
        await using (stream.ConfigureAwait(false))
        {
            StreamReader reader = new(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: -1, leaveOpen: true);
            await foreach (ReadOnlyMemory<char> chunk in ReadText(reader, bufferSize, ct).ConfigureAwait(false))
            {
                yield return chunk;
            }
        }
    }

    private static string WriteIndented(JavaScriptEncoder encoder, Action<Utf8JsonWriter> write)
    {
        using PooledBufferWriter buffer = new();
        // "\n" on every OS (the default is Environment.NewLine), so markers and index callbacks see
        // the same text everywhere
        JsonWriterOptions options = new() { Indented = true, NewLine = "\n", Encoder = encoder };
        using (Utf8JsonWriter writer = new(buffer, options))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static LineSnap CreateLines(IEnumerable<string> lines, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(lines);

        // The elements are read now, as every synchronous input is; only the references are copied,
        // not the text (design.md §8)
        return new(default, target, LineSeparator, [], null, [.. lines]);
    }

    // Binary inputs (design.md §6.4)

    [OverloadResolutionPriority(1)]   // As on Snapshot.SnapBinary
    public static BinarySnap CreateBinary(ReadOnlySpan<byte> bytes, SnapshotTarget target) =>
        new(bytes, target with { Format = SnapshotFormat.Binary });

    public static BinarySnap CreateBinary(ReadOnlyMemory<byte> bytes, SnapshotTarget target) => CreateBinary(bytes.Span, target);

    public static BinarySnap CreateBinary(ReadOnlySequence<byte> bytes, SnapshotTarget target) =>
        new(bytes.ToArray(), target with { Format = SnapshotFormat.Binary });

    /// <summary>Enumerates the fragments at once and concatenates them.</summary>
    public static BinarySnap CreateBinary(IEnumerable<ReadOnlyMemory<byte>> fragments, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(fragments);

        ArrayBufferWriter<byte> buffer = new();
        foreach (ReadOnlyMemory<byte> fragment in fragments)
        {
            buffer.Write(fragment.Span);
        }

        return new(buffer.WrittenSpan, target with { Format = SnapshotFormat.Binary });
    }

    /// <summary>Runs the writer at once.</summary>
    public static BinarySnap CreateBinary<T>(T value, SnapBinaryWriter<T> writer, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(writer);

        ArrayBufferWriter<byte> buffer = new();
        writer(buffer, value);
        return new(buffer.WrittenSpan, target with { Format = SnapshotFormat.Binary });
    }

    /// <summary>Reads the stream when the snapshot runs and disposes it.</summary>
    public static AsyncBinarySnap CreateBinary(Stream stream, SnapshotTarget target)
    {
        ThrowIfNullOrAtEnd(stream);
        return new(new AsyncBinaryState(stream, target with { Format = SnapshotFormat.Binary }, CancellationToken.None));
    }

    /// <summary>Reads the pipe the same way as a stream (design.md §5.2) and completes it.</summary>
    public static AsyncBinarySnap CreateBinary(PipeReader reader, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return CreateBinary(reader.AsStream(), target);
    }

    /// <summary>Runs the writer when the snapshot runs and reads its bytes while it writes (design.md §6.4).</summary>
    public static AsyncBinarySnap CreateBinary<T>(T value, AsyncSnapBinaryWriter<T> writer, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(writer);
        return CreateBinary(new WriterStream((stream, ct) => writer(stream, value, ct)), target);
    }

    /// <summary>Reads the fragments when the snapshot runs, one at a time, and concatenates them.</summary>
    public static AsyncBinarySnap CreateBinary(IAsyncEnumerable<ReadOnlyMemory<byte>> fragments, SnapshotTarget target)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        return CreateBinary(new FragmentStream(fragments), target);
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
        return Async((_, ct) => RejectInvalidUtf8(Decode(utf8Fragments, StrictUtf8, ct), ct), target);
    }

    /// <summary>Reads the stream as UTF-8 (a byte order mark selects its encoding) and disposes it.</summary>
    public static AsyncWholeSnap Create(Stream utf8, SnapshotTarget target)
    {
        ThrowIfNullOrAtEnd(utf8);
        return Async(
            (size, ct) => RejectInvalidUtf8(ReadText(new StreamReader(utf8, StrictUtf8, detectEncodingFromByteOrderMarks: true), size, ct), ct),
            target);
    }

    /// <summary>Turns the decoder's exception for bytes that are not UTF-8 into <see cref="NotUtf8"/>.</summary>
    private static async IAsyncEnumerable<ReadOnlyMemory<char>> RejectInvalidUtf8(
        IAsyncEnumerable<ReadOnlyMemory<char>> chunks, [EnumeratorCancellation] CancellationToken ct)
    {
        ConfiguredCancelableAsyncEnumerable<ReadOnlyMemory<char>>.Enumerator enumerator =
            chunks.WithCancellation(ct).ConfigureAwait(false).GetAsyncEnumerator();
        await using (enumerator)
        {
            while (true)
            {
                try
                {
                    if (!await enumerator.MoveNextAsync())
                    {
                        break;
                    }
                }
                catch (DecoderFallbackException error)
                {
                    throw NotUtf8(error);
                }

                yield return enumerator.Current;
            }
        }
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

        // The elements are the source, not chunks of text: the state reads them when the snapshot runs
        return new(new AsyncSnapState(static (_, _) => throw new System.Diagnostics.UnreachableException(), target) with
        {
            Separators = LineSeparator,
            Lines = lines,
        });
    }

    private static AsyncWholeSnap Async(ChunkSource source, SnapshotTarget target) => new(new AsyncSnapState(source, target));

    /// <summary>
    /// Rejects a seekable stream that has content and is already at its end (design.md §5). The
    /// snapshot would be empty, and the usual cause is content that was just written to the stream
    /// without <c>Position = 0</c>. The stream is read from its position and never moved back, so a
    /// position that the caller set on purpose is kept. A rejected stream is not disposed.
    /// </summary>
    private static void ThrowIfNullOrAtEnd(Stream stream, [CallerArgumentExpression(nameof(stream))] string? paramName = null)
    {
        ArgumentNullException.ThrowIfNull(stream, paramName);
        if (stream.CanSeek && stream.Length > 0 && stream.Position >= stream.Length)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The stream is at its end (position {stream.Position} of {stream.Length}), so the snapshot would be empty. If the content was just written to it, set Position = 0 before the call."),
                paramName);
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

    private static async IAsyncEnumerable<ReadOnlyMemory<char>> Decode(
        IAsyncEnumerable<ReadOnlyMemory<byte>> fragments, Encoding encoding, [EnumeratorCancellation] CancellationToken ct)
    {
        FragmentDecoder decoder = new(encoding);
        await foreach (ReadOnlyMemory<byte> fragment in fragments.WithCancellation(ct).ConfigureAwait(false))
        {
            yield return decoder.Decode(fragment.Span);
        }

        yield return decoder.Decode([], flush: true);
    }

    /// <summary>Drops a leading U+FEFF, which a reader keeps when its encoding has no preamble.</summary>
    private static async IAsyncEnumerable<ReadOnlyMemory<char>> SkipByteOrderMark(IAsyncEnumerable<ReadOnlyMemory<char>> chunks)
    {
        bool started = false;
        await foreach (ReadOnlyMemory<char> chunk in chunks.ConfigureAwait(false))
        {
            if (started || chunk.IsEmpty)
            {
                yield return chunk;
                continue;
            }

            started = true;
            yield return chunk.Span[0] == FragmentDecoder.ByteOrderMark ? chunk[1..] : chunk;
        }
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
