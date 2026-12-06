using System.Buffers;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>Byte inputs with an explicit encoding (design.md §5.5).</summary>
public class EncodingTests
{
    private const string Text = "café 中文";

    private static readonly Encoding Utf16 = Encoding.Unicode;

    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private async Task<string> Received(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllText(Target.ReceivedPath);
    }

    private static async IAsyncEnumerable<ReadOnlyMemory<byte>> Produce(
        IEnumerable<ReadOnlyMemory<byte>> fragments, [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (ReadOnlyMemory<byte> fragment in fragments)
        {
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            yield return fragment;
        }
    }

    /// <summary>Odd-sized pieces, so every UTF-16 character is split across two fragments.</summary>
    private static List<ReadOnlyMemory<byte>> OddFragments(byte[] bytes) =>
        [bytes.AsMemory(0, 1), bytes.AsMemory(1, 4), bytes.AsMemory(5)];

    // Every input decodes with the given encoding

    [Test]
    public async Task Span_IsDecodedWithTheEncoding()
    {
        string received = await Received(() => SnapFactory.Create(Encoding.Latin1.GetBytes("café"), Encoding.Latin1, Target));

        await Assert.That(received).IsEqualTo("café");
    }

    [Test]
    public async Task Sequence_DecodesCharactersSplitAcrossSegments()
    {
        ReadOnlySequence<byte> sequence = Segments.Split(Utf16.GetBytes(Text), 1, 5);

        string received = await Received(() => SnapFactory.Create(sequence, Utf16, Target));

        await Assert.That(received).IsEqualTo(Text);
    }

    [Test]
    public async Task Fragments_DecodeCharactersSplitAcrossFragments()
    {
        List<ReadOnlyMemory<byte>> fragments = OddFragments(Utf16.GetBytes(Text));

        string sync = await Received(() => SnapFactory.Create(fragments, Utf16, Target));
        string async = await Received(() => SnapFactory.Create(Produce(fragments), Utf16, Target));

        await Assert.That(sync).IsEqualTo(Text);
        await Assert.That(async).IsEqualTo(Text);
    }

    [Test]
    public async Task Stream_IsDecodedWithTheEncoding_AndDisposed()
    {
        MemoryStream stream = new(Utf16.GetBytes(Text));

        string received = await Received(() => SnapFactory.Create(stream, Utf16, Target));

        await Assert.That(received).IsEqualTo(Text);
        await Assert.That(stream.CanRead).IsFalse();
    }

    [Test]
    public async Task PipeReader_IsDecodedWithTheEncoding_AndSupportsLineMode()
    {
        PipeReader reader = PipeReader.Create(new ReadOnlySequence<byte>(Encoding.Latin1.GetBytes("café\r\nnoise\r\nthé")));

        string received = await Received(() => SnapFactory.Create(reader, Encoding.Latin1, Target).Split().Exclude(Line.Is("noise")));

        await Assert.That(received).IsEqualTo("café\nthé\n");
    }

    // Byte order marks: the encoding's own BOM is skipped, another one is not detected

    [Test]
    public async Task OwnByteOrderMark_IsSkipped_ForEveryInput()
    {
        byte[] bytes = [.. Utf16.Preamble, .. Utf16.GetBytes(Text)];

        string span = await Received(() => SnapFactory.Create(bytes, Utf16, Target));
        string sequence = await Received(() => SnapFactory.Create(Segments.Split(bytes, 1, 5), Utf16, Target));
        string fragments = await Received(() => SnapFactory.Create(OddFragments(bytes), Utf16, Target));
        string asyncFragments = await Received(() => SnapFactory.Create(Produce(OddFragments(bytes)), Utf16, Target));
        string stream = await Received(() => SnapFactory.Create(new MemoryStream(bytes), Utf16, Target));

        await Assert.That(new[] { span, sequence, fragments, asyncFragments, stream }).IsEquivalentTo([Text, Text, Text, Text, Text], CollectionOrdering.Matching);
    }

    [Test]
    public async Task OwnByteOrderMark_IsSkipped_AlsoWhenTheEncodingWritesNone()
    {
        // new UTF8Encoding(false) has an empty Preamble, so StreamReader alone would keep U+FEFF
        UTF8Encoding utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
        byte[] bytes = [.. Encoding.UTF8.Preamble, .. "x"u8];

        string span = await Received(() => SnapFactory.Create(bytes, utf8NoBom, Target));
        string stream = await Received(() => SnapFactory.Create(new MemoryStream(bytes), utf8NoBom, Target));

        await Assert.That(span).IsEqualTo("x");
        await Assert.That(stream).IsEqualTo("x");
    }

    [Test]
    public async Task AnotherEncodingsByteOrderMark_DoesNotChangeTheEncoding()
    {
        // A UTF-16 BOM (FF FE) in front of Latin-1 text. Without an explicit encoding a stream would switch to UTF-16.
        byte[] bytes = [.. Utf16.Preamble, .. Encoding.Latin1.GetBytes("café")];

        string span = await Received(() => SnapFactory.Create(bytes, Encoding.Latin1, Target));
        string stream = await Received(() => SnapFactory.Create(new MemoryStream(bytes), Encoding.Latin1, Target));

        await Assert.That(span).IsEqualTo("ÿþcafé");
        await Assert.That(stream).IsEqualTo(span);
    }

    // Bytes that are not UTF-8: an input without an encoding fails, an explicit encoding replaces them

    /// <summary>"a", a byte that is never UTF-8, "b", and a character that is cut off at the end.</summary>
    private static readonly byte[] NotUtf8 = [(byte)'a', 0xFF, (byte)'b', 0xE4, 0xB8];

    public static IEnumerable<Func<(string Name, Func<byte[], SnapshotTarget, Task> Snap)>> InputsWithoutAnEncoding()
    {
        yield return () => ("span", (bytes, target) => SnapFactory.Create(bytes.AsSpan(), target));
        yield return () => ("memory", (bytes, target) => SnapFactory.Create(new ReadOnlyMemory<byte>(bytes), target));
        yield return () => ("sequence", (bytes, target) => SnapFactory.Create(Segments.Split(bytes, 1, 3), target));
        yield return () => ("fragments", (bytes, target) => SnapFactory.Create(OddFragments(bytes), target));
        yield return () => ("async fragments", (bytes, target) => SnapFactory.Create(Produce(OddFragments(bytes)), target));
        yield return () => ("stream", (bytes, target) => SnapFactory.Create(new MemoryStream(bytes), target));
        yield return () => ("pipe", (bytes, target) => SnapFactory.Create(PipeReader.Create(new MemoryStream(bytes)), target));
    }

    [Test]
    [MethodDataSource(nameof(InputsWithoutAnEncoding))]
    public async Task BytesThatAreNotUtf8_Fail_WithoutAnEncoding(string name, Func<byte[], SnapshotTarget, Task> snap)
    {
        // A synchronous input fails at the call, an asynchronous one when the snapshot runs
        InvalidDataException? error = await Assert.ThrowsAsync<InvalidDataException>(async () => await snap(NotUtf8, Target));

        await Assert.That(error!.Message).Contains("not valid UTF-8");
        await Assert.That(error.Message).Contains("SnapBinary(...)");
        await Assert.That(error.Message).Contains("Snap(bytes, encoding)");
        await Assert.That(error.InnerException).IsTypeOf<DecoderFallbackException>();
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    [MethodDataSource(nameof(InputsWithoutAnEncoding))]
    public async Task BytesThatAreNotUtf8_AfterAByteOrderMark_Fail_WithoutAnEncoding(string name, Func<byte[], SnapshotTarget, Task> snap)
    {
        byte[] bytes = [.. Encoding.UTF8.Preamble, .. NotUtf8];

        await Assert.ThrowsAsync<InvalidDataException>(async () => await snap(bytes, Target));
    }

    [Test]
    [MethodDataSource(nameof(InputsWithoutAnEncoding))]
    public async Task ValidUtf8_WithAByteOrderMark_IsDecoded_WithoutAnEncoding(string name, Func<byte[], SnapshotTarget, Task> snap)
    {
        byte[] bytes = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(Text)];

        string received = await Received(() => snap(bytes, Target));

        await Assert.That(received).IsEqualTo(Text);
    }

    [Test]
    public async Task BytesThatAreNotUtf8_BecomeTheReplacementCharacter_WithAnExplicitEncoding()
    {
        const string replaced = "a�b�";

        string span = await Received(() => SnapFactory.Create(NotUtf8, Encoding.UTF8, Target));
        string stream = await Received(() => SnapFactory.Create(new MemoryStream(NotUtf8), Encoding.UTF8, Target));

        await Assert.That(span).IsEqualTo(replaced);
        await Assert.That(stream).IsEqualTo(replaced);
    }

    [Test]
    public async Task Stream_WithAUtf16ByteOrderMark_IsStillReadAsUtf16_WithoutAnEncoding()
    {
        byte[] bytes = [.. Utf16.Preamble, .. Utf16.GetBytes(Text)];

        string received = await Received(() => SnapFactory.Create(new MemoryStream(bytes), Target));

        await Assert.That(received).IsEqualTo(Text);
    }

    // Arguments

    [Test]
    public async Task NullEncoding_ThrowsAtOnce()
    {
        byte[] bytes = [1];

        await Assert.That(() => { _ = SnapFactory.Create(bytes, (Encoding)null!, Target); }).Throws<ArgumentNullException>();
        await Assert.That(() => { _ = SnapFactory.Create(new ReadOnlySequence<byte>(bytes), (Encoding)null!, Target); }).Throws<ArgumentNullException>();
        await Assert.That(() => { _ = SnapFactory.Create(OddFragments(new byte[6]), (Encoding)null!, Target); }).Throws<ArgumentNullException>();
        await Assert.That(() => SnapFactory.Create(Produce([]), (Encoding)null!, Target)).Throws<ArgumentNullException>();
        await Assert.That(() => SnapFactory.Create(new MemoryStream(bytes), (Encoding)null!, Target)).Throws<ArgumentNullException>();
        await Assert.That(() => SnapFactory.Create(PipeReader.Create(new MemoryStream(bytes)), (Encoding)null!, Target)).Throws<ArgumentNullException>();
    }
}
