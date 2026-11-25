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
    /// <summary>U+FEFF, the byte order mark as a decoded character.</summary>
    private const char ByteOrderMark = (char)0xFEFF;

    public static WholeSnap Create(string value, SnapshotTarget target) => new(value.AsSpan(), target);

    public static WholeSnap Create(ReadOnlySpan<char> value, SnapshotTarget target) => new(value, target);

    public static WholeSnap Create(ReadOnlySpan<byte> utf8, SnapshotTarget target)
    {
        ReadOnlySpan<byte> bom = Encoding.UTF8.Preamble;
        if (utf8.StartsWith(bom))
        {
            utf8 = utf8[bom.Length..];
        }

        return new(Encoding.UTF8.GetString(utf8), target);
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

        // A stateful decoder, because a multi-byte character can be split across two fragments
        Decoder decoder = Encoding.UTF8.GetDecoder();
        StringBuilder sb = new();
        char[] buffer = [];
        foreach (ReadOnlyMemory<byte> fragment in utf8Fragments)
        {
            Decode(decoder, fragment.Span, flush: false, sb, ref buffer);
        }

        Decode(decoder, [], flush: true, sb, ref buffer);

        string text = sb.ToString();
        return new(text.StartsWith(ByteOrderMark) ? text[1..] : text, target);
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
        return new(string.Join('\n', lines), target, ["\n"], [], null);
    }

    private static void Decode(Decoder decoder, ReadOnlySpan<byte> bytes, bool flush, StringBuilder sb, ref char[] buffer)
    {
        int count = decoder.GetCharCount(bytes, flush);
        if (buffer.Length < count)
        {
            buffer = new char[count];
        }

        int written = decoder.GetChars(bytes, buffer, flush);
        sb.Append(buffer, 0, written);
    }
}
