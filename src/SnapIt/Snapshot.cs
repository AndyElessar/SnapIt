using System.Buffers;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace SnapIt;

/// <summary>Entry point for snapshot tests. Intended to be used via <c>using static SnapIt.Snapshot;</c>.</summary>
/// <remarks>
/// Every method here is intercepted by the SnapIt source generator, which supplies the snapshot file
/// location. If a body runs, the generator is not enabled. Supported inputs: design.md §5.
/// </remarks>
public static class Snapshot
{
    /// <summary>Creates a snapshot of a string.</summary>
    public static WholeSnap Snap(string value) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of an interpolated string, formatted with the invariant culture so it does
    /// not depend on the culture of the machine. Write <c>Snap($"...")</c>; no <c>ref</c> is needed.
    /// </summary>
    public static WholeSnap Snap(ref InvariantInterpolatedStringHandler value) => throw NotIntercepted();

    /// <summary>Creates a snapshot of text.</summary>
    public static WholeSnap Snap(ReadOnlySpan<char> value) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of UTF-8 text. A leading byte order mark is ignored. Bytes that are not
    /// valid UTF-8 throw <see cref="InvalidDataException"/>, as for every byte input without an
    /// <see cref="Encoding"/>: use <c>SnapBinary</c> for binary content, or pass the encoding.
    /// </summary>
    [OverloadResolutionPriority(1)]   // An ArraySegment<byte> converts to a span and to a memory: take the span
    public static WholeSnap Snap(ReadOnlySpan<byte> utf8) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of UTF-8 text. A leading byte order mark is ignored. Also takes a
    /// <see cref="Memory{T}"/>, which would otherwise bind to <see cref="Snap(object?)"/>.
    /// </summary>
    public static WholeSnap Snap(ReadOnlyMemory<byte> utf8) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of UTF-8 text in one or more segments. A leading byte order mark is ignored,
    /// and a character may span two segments.
    /// </summary>
    public static WholeSnap Snap(ReadOnlySequence<byte> utf8) => throw NotIntercepted();

    /// <summary>Creates a snapshot of text fragments, which are concatenated (for example streamed tokens).</summary>
    public static WholeSnap Snap(IEnumerable<string> fragments) => throw NotIntercepted();

    /// <inheritdoc cref="Snap(IEnumerable{string})"/>
    public static WholeSnap Snap(IEnumerable<ReadOnlyMemory<char>> fragments) => throw NotIntercepted();

    /// <summary>Creates a snapshot of UTF-8 fragments, which are concatenated. A character may span two fragments.</summary>
    public static WholeSnap Snap(IEnumerable<ReadOnlyMemory<byte>> utf8Fragments) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of <see cref="object.ToString"/>, called with the invariant culture;
    /// <c>null</c> becomes the text <c>null</c>.
    /// SNAP002 warns when the type does not override <see cref="object.ToString"/>.
    /// </summary>
    public static WholeSnap Snap(object? value) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of an exception: its type and its message, without the stack trace;
    /// <c>null</c> becomes the text <c>null</c>. Each inner exception follows on a line that starts
    /// with <c>---&gt;</c>, and an <see cref="AggregateException"/> has all its inner exceptions.
    /// To snapshot the text of <see cref="Exception.ToString"/>, cast the exception to <see cref="object"/>.
    /// </summary>
    public static WholeSnap Snap(Exception? exception) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of the text that <paramref name="writer"/> writes for the value, for example
    /// with a serializer SnapIt does not know. The writer runs at once, with the invariant culture.
    /// </summary>
    public static WholeSnap Snap<T>(T value, SnapWriter<T> writer) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of the text that an asynchronous <paramref name="writer"/> writes for the
    /// value. The writer runs when the snapshot runs, with the invariant culture, and the text is
    /// compared while it is written.
    /// </summary>
    public static AsyncWholeSnap Snap<T>(T value, AsyncSnapWriter<T> writer) => throw NotIntercepted();

    /// <summary>Creates a snapshot of asynchronously produced text fragments, which are concatenated.</summary>
    public static AsyncWholeSnap Snap(IAsyncEnumerable<string> fragments) => throw NotIntercepted();

    /// <inheritdoc cref="Snap(IAsyncEnumerable{string})"/>
    public static AsyncWholeSnap Snap(IAsyncEnumerable<ReadOnlyMemory<char>> fragments) => throw NotIntercepted();

    /// <summary>Creates a snapshot of asynchronously produced UTF-8 fragments, which are concatenated.</summary>
    public static AsyncWholeSnap Snap(IAsyncEnumerable<ReadOnlyMemory<byte>> utf8Fragments) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of a UTF-8 stream and disposes the stream. The stream is read asynchronously
    /// when the snapshot runs, from its current position. A seekable stream that is already at its end
    /// throws <see cref="ArgumentException"/>: set <c>Position = 0</c> after writing to it. Bytes
    /// that are not valid UTF-8 fail the snapshot with <see cref="InvalidDataException"/>.
    /// </summary>
    public static AsyncWholeSnap Snap(Stream utf8) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of a UTF-8 pipe and completes the reader. The pipe is read asynchronously
    /// when the snapshot runs, the same way as a <see cref="Stream"/>.
    /// </summary>
    public static AsyncWholeSnap Snap(PipeReader utf8) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of a text reader and disposes the reader. The reader is read asynchronously
    /// when the snapshot runs.
    /// </summary>
    public static AsyncWholeSnap Snap(TextReader reader) => throw NotIntercepted();

    // Byte inputs with an explicit encoding (design.md §5.5). A leading byte order mark of that
    // encoding is ignored; no other encoding is detected.

    /// <summary>Creates a snapshot of text in the given encoding.</summary>
    [OverloadResolutionPriority(1)]   // As for Snap(ReadOnlySpan<byte>)
    public static WholeSnap Snap(ReadOnlySpan<byte> bytes, Encoding encoding) => throw NotIntercepted();

    /// <inheritdoc cref="Snap(ReadOnlySpan{byte}, Encoding)"/>
    public static WholeSnap Snap(ReadOnlyMemory<byte> bytes, Encoding encoding) => throw NotIntercepted();

    /// <summary>Creates a snapshot of text in the given encoding, in one or more segments. A character may span two segments.</summary>
    public static WholeSnap Snap(ReadOnlySequence<byte> bytes, Encoding encoding) => throw NotIntercepted();

    /// <summary>Creates a snapshot of fragments in the given encoding, which are concatenated. A character may span two fragments.</summary>
    public static WholeSnap Snap(IEnumerable<ReadOnlyMemory<byte>> fragments, Encoding encoding) => throw NotIntercepted();

    /// <summary>Creates a snapshot of asynchronously produced fragments in the given encoding, which are concatenated.</summary>
    public static AsyncWholeSnap Snap(IAsyncEnumerable<ReadOnlyMemory<byte>> fragments, Encoding encoding) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of a stream in the given encoding and disposes the stream. The stream is read
    /// asynchronously when the snapshot runs, from its current position. A seekable stream that is
    /// already at its end throws <see cref="ArgumentException"/>.
    /// </summary>
    public static AsyncWholeSnap Snap(Stream stream, Encoding encoding) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of a pipe in the given encoding and completes the reader. The pipe is read
    /// asynchronously when the snapshot runs.
    /// </summary>
    public static AsyncWholeSnap Snap(PipeReader reader, Encoding encoding) => throw NotIntercepted();

    // JSON inputs (design.md §5.1): the snapshot is indented JSON in an .expected.json file

    /// <summary>
    /// Creates a snapshot of JSON text, rewritten as indented JSON. The text must be one JSON value;
    /// invalid JSON throws <see cref="JsonException"/>.
    /// </summary>
    public static WholeSnap SnapJson(string json, SnapJsonOptions options = SnapJsonOptions.None) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of UTF-8 JSON, rewritten as indented JSON. The bytes must be one JSON value;
    /// invalid JSON throws <see cref="JsonException"/>. A leading byte order mark is ignored.
    /// </summary>
    [OverloadResolutionPriority(1)]   // An ArraySegment<byte> converts to a span and to a memory: take the span
    public static WholeSnap SnapJson(ReadOnlySpan<byte> utf8Json, SnapJsonOptions options = SnapJsonOptions.None) => throw NotIntercepted();

    /// <inheritdoc cref="SnapJson(ReadOnlySpan{byte}, SnapJsonOptions)"/>
    public static WholeSnap SnapJson(ReadOnlyMemory<byte> utf8Json, SnapJsonOptions options = SnapJsonOptions.None) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of UTF-8 JSON in one or more segments, rewritten as indented JSON. The
    /// segments must be one JSON value; invalid JSON throws <see cref="JsonException"/>. A leading
    /// byte order mark is ignored.
    /// </summary>
    public static WholeSnap SnapJson(ReadOnlySequence<byte> utf8Json, SnapJsonOptions options = SnapJsonOptions.None) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of one JSON value, rewritten as indented JSON. The value is read from a copy
    /// of the reader, so the caller's reader does not move: a new reader gives its first value, a
    /// reader on a property name gives that property's value. Invalid JSON throws
    /// <see cref="JsonException"/>.
    /// </summary>
    public static WholeSnap SnapJson(Utf8JsonReader reader, SnapJsonOptions options = SnapJsonOptions.None) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of the value serialized as indented JSON with source-generated metadata
    /// (NativeAOT-safe).
    /// </summary>
    public static WholeSnap SnapJson<T>(T value, JsonTypeInfo<T> typeInfo, SnapJsonOptions options = SnapJsonOptions.None) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of a UTF-8 JSON stream, rewritten as indented JSON, and disposes the stream.
    /// The stream is read asynchronously when the snapshot runs, from its current position, so invalid
    /// JSON throws <see cref="JsonException"/> there. A leading byte order mark is ignored. A seekable
    /// stream that is already at its end throws <see cref="ArgumentException"/>.
    /// </summary>
    public static AsyncWholeSnap SnapJson(Stream utf8Json, SnapJsonOptions options = SnapJsonOptions.None) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot of a UTF-8 JSON pipe, rewritten as indented JSON, and completes the reader.
    /// The pipe is read asynchronously when the snapshot runs, the same way as a <see cref="Stream"/>.
    /// </summary>
    public static AsyncWholeSnap SnapJson(PipeReader utf8Json, SnapJsonOptions options = SnapJsonOptions.None) => throw NotIntercepted();

    /// <summary>Creates a snapshot in line mode, where each element is one line.</summary>
    public static LineSnap SnapLines(IEnumerable<string> lines) => throw NotIntercepted();

    /// <summary>
    /// Creates a snapshot in line mode of asynchronously produced lines, where each element is one
    /// line. The lines are read when the snapshot runs.
    /// </summary>
    public static AsyncLineSnap SnapLines(IAsyncEnumerable<string> lines) => throw NotIntercepted();

    /// <summary>
    /// Creates a binary snapshot: the bytes are compared with the expected <c>.bin</c> file as they
    /// are, without decoding or newline handling.
    /// </summary>
    [OverloadResolutionPriority(1)]   // An ArraySegment<byte> converts to a span and to a memory: take the span
    public static BinarySnap SnapBinary(ReadOnlySpan<byte> bytes) => throw NotIntercepted();

    /// <inheritdoc cref="SnapBinary(ReadOnlySpan{byte})"/>
    public static BinarySnap SnapBinary(ReadOnlyMemory<byte> bytes) => throw NotIntercepted();

    /// <inheritdoc cref="SnapBinary(ReadOnlySpan{byte})"/>
    public static BinarySnap SnapBinary(ReadOnlySequence<byte> bytes) => throw NotIntercepted();

    /// <summary>Creates a binary snapshot of byte fragments, which are concatenated.</summary>
    public static BinarySnap SnapBinary(IEnumerable<ReadOnlyMemory<byte>> fragments) => throw NotIntercepted();

    /// <summary>
    /// Creates a binary snapshot of the bytes that <paramref name="writer"/> writes for the value, for
    /// example with a binary serializer. The writer runs at once.
    /// </summary>
    public static BinarySnap SnapBinary<T>(T value, SnapBinaryWriter<T> writer) => throw NotIntercepted();

    /// <summary>
    /// Creates a binary snapshot of the bytes that an asynchronous <paramref name="writer"/> writes
    /// for the value. The writer runs when the snapshot runs, and the bytes are compared while they
    /// are written.
    /// </summary>
    public static AsyncBinarySnap SnapBinary<T>(T value, AsyncSnapBinaryWriter<T> writer) => throw NotIntercepted();

    /// <summary>
    /// Creates a binary snapshot of a stream and disposes the stream. The stream is read asynchronously
    /// when the snapshot runs, from its current position. A seekable stream that is already at its end
    /// throws <see cref="ArgumentException"/>.
    /// </summary>
    public static AsyncBinarySnap SnapBinary(Stream stream) => throw NotIntercepted();

    /// <summary>
    /// Creates a binary snapshot of a pipe and completes the reader. The pipe is read asynchronously
    /// when the snapshot runs, the same way as a <see cref="Stream"/>.
    /// </summary>
    public static AsyncBinarySnap SnapBinary(PipeReader reader) => throw NotIntercepted();

    /// <summary>
    /// Creates a binary snapshot of asynchronously produced byte fragments, which are concatenated.
    /// The fragments are read when the snapshot runs.
    /// </summary>
    public static AsyncBinarySnap SnapBinary(IAsyncEnumerable<ReadOnlyMemory<byte>> fragments) => throw NotIntercepted();

    private static InvalidOperationException NotIntercepted() =>
        new("Snap() was not intercepted. Make sure the SnapIt source generator is enabled for this project.");
}
