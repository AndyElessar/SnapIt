using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SnapIt.Internal;

namespace SnapIt.Tests;

public record Person(string Name, int Age);

[JsonSerializable(typeof(Person))]
public partial class PersonContext : JsonSerializerContext;

/// <summary>Every SnapFactory input (design.md §5).</summary>
public class InputTypesTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    /// <summary>Runs the snapshot (it fails because there is no expected file) and returns the received content.</summary>
    private async Task<string> Received(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllText(Target.ReceivedPath);
    }

    [Test]
    public async Task Utf8Bytes_AreDecoded_AndBomIsIgnored()
    {
        byte[] bytes = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("中文 text")];

        string received = await Received(() => SnapFactory.Create((ReadOnlySpan<byte>)bytes, Target));

        await Assert.That(received).IsEqualTo("中文 text");
    }

    [Test]
    public async Task Utf8Sequence_SingleSegment_IsDecoded()
    {
        ReadOnlySequence<byte> sequence = new(Encoding.UTF8.GetBytes("中文 text"));

        string received = await Received(() => SnapFactory.Create(sequence, Target));

        await Assert.That(received).IsEqualTo("中文 text");
    }

    [Test]
    public async Task Utf8Sequence_DecodesCharactersSplitAcrossSegments()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("中文");   // 3 bytes per character

        string received = await Received(() => SnapFactory.Create(Segments.Split(bytes, 2, 4), Target));

        await Assert.That(received).IsEqualTo("中文");
    }

    [Test]
    public async Task Utf8Sequence_IgnoresBomSplitAcrossSegments()
    {
        byte[] bytes = [.. Encoding.UTF8.Preamble, .. "ab"u8];

        string received = await Received(() => SnapFactory.Create(Segments.Split(bytes, 1, 2), Target));

        await Assert.That(received).IsEqualTo("ab");
    }

    [Test]
    public async Task Utf8Sequence_Empty_IsEmptyContent()
    {
        string received = await Received(() => SnapFactory.Create(ReadOnlySequence<byte>.Empty, Target));

        await Assert.That(received).IsEqualTo("");
    }

    [Test]
    public async Task StringFragments_AreConcatenated()
    {
        string received = await Received(() => SnapFactory.Create(new List<string> { "Hel", "lo", " world" }, Target));

        await Assert.That(received).IsEqualTo("Hello world");
    }

    [Test]
    public async Task CharMemoryFragments_AreConcatenated()
    {
        ReadOnlyMemory<char>[] fragments = ["ab".AsMemory(), "cd".AsMemory(1)];

        string received = await Received(() => SnapFactory.Create(fragments, Target));

        await Assert.That(received).IsEqualTo("abd");
    }

    [Test]
    public async Task Utf8Fragments_DecodeCharactersSplitAcrossFragments()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("中文");   // 3 bytes per character
        ReadOnlyMemory<byte>[] fragments = [bytes.AsMemory(0, 2), bytes.AsMemory(2, 3), bytes.AsMemory(5)];

        string received = await Received(() => SnapFactory.Create(fragments, Target));

        await Assert.That(received).IsEqualTo("中文");
    }

    [Test]
    public async Task Object_UsesToString()
    {
        string received = await Received(() => SnapFactory.Create((object)new Person("Ann", 30), Target));

        await Assert.That(received).IsEqualTo("Person { Name = Ann, Age = 30 }");
    }

    [Test]
    public async Task NullObject_IsTheTextNull()
    {
        string received = await Received(() => SnapFactory.Create((object?)null, Target));

        await Assert.That(received).IsEqualTo("null");
    }

    [Test]
    public async Task Json_IsIndented_AndKeepsNonAsciiText()
    {
        string received = await Received(() => SnapFactory.Create(new Person("安", 30), PersonContext.Default.Person, Target));

        await Assert.That(received).IsEqualTo("""
            {
              "Name": "安",
              "Age": 30
            }
            """.ReplaceLineEndings("\n"));
    }

    // Utf8JsonReader (design.md §5.1)

    private static readonly byte[] SmallJson = """{"id":1,"items":[1,2],"name":"x"}"""u8.ToArray();

    /// <summary>A reader over <paramref name="json"/> after <paramref name="reads"/> calls to Read().</summary>
    private static Utf8JsonReader ReaderAt(byte[] json, int reads)
    {
        Utf8JsonReader reader = new(json);
        for (int i = 0; i < reads; i++)
        {
            reader.Read();
        }

        return reader;
    }

    [Test]
    public async Task JsonReader_IsIndented_AndKeepsOrderDuplicatesAndNumberText()
    {
        byte[] json = Encoding.UTF8.GetBytes("""{"b":1.0,"a":"café","a":[true,null]}""");

        string received = await Received(() => SnapFactory.Create(new Utf8JsonReader(json), Target));

        await Assert.That(received).IsEqualTo("""
            {
              "b": 1.0,
              "a": "café",
              "a": [
                true,
                null
              ]
            }
            """.ReplaceLineEndings("\n"));
    }

    [Test]
    [Arguments(4)]   // On the property name "items"
    [Arguments(5)]   // On StartArray
    public async Task JsonReader_OnPropertyNameOrStartArray_ReadsTheArray(int reads)
    {
        string received = await Received(() => SnapFactory.Create(ReaderAt(SmallJson, reads), Target));

        await Assert.That(received).IsEqualTo("[\n  1,\n  2\n]");
    }

    [Test]
    public async Task JsonReader_OnPrimitive_ReadsOnlyThatValue()
    {
        string received = await Received(() => SnapFactory.Create(ReaderAt(SmallJson, 3), Target));

        await Assert.That(received).IsEqualTo("1");
    }

    [Test]
    public async Task JsonReader_OnStartObject_ReadsTheWholeObject()
    {
        string received = await Received(() => SnapFactory.Create(ReaderAt(SmallJson, 1), Target));

        await Assert.That(received).IsEqualTo("{\n  \"id\": 1,\n  \"items\": [\n    1,\n    2\n  ],\n  \"name\": \"x\"\n}");
    }

    [Test]
    public async Task JsonReader_ReadsOnlyOneValue_AndIgnoresTheRest()
    {
        string received = await Received(() => SnapFactory.Create(new Utf8JsonReader("""{"a":1} not json"""u8), Target));

        await Assert.That(received).IsEqualTo("{\n  \"a\": 1\n}");
    }

    [Test]
    public async Task JsonReader_CallersReader_DoesNotMove()
    {
        (long before, long after, Task snap) = SnapAndMeasure();

        await Assert.ThrowsAsync<SnapshotMismatchException>(() => snap);
        await Assert.That(after).IsEqualTo(before);

        (long, long, Task) SnapAndMeasure()
        {
            Utf8JsonReader reader = ReaderAt(SmallJson, 1);
            long consumed = reader.BytesConsumed;
            Task task = SnapFactory.Create(reader, Target);
            return (consumed, reader.BytesConsumed, task);
        }
    }

    [Test]
    public async Task JsonReader_OverMultiSegmentSequence()
    {
        ReadOnlySequence<byte> sequence = Segments.Split(Encoding.UTF8.GetBytes("""{"name":"中文"}"""), 3, 11);

        string received = await Received(() => SnapFactory.Create(new Utf8JsonReader(sequence), Target));

        await Assert.That(received).IsEqualTo("{\n  \"name\": \"中文\"\n}");
    }

    [Test]
    public async Task JsonReader_InvalidJson_ThrowsJsonException()
    {
        await Assert.ThrowsAsync<JsonException>(() => SnapFactory.Create(new Utf8JsonReader("""{"a":}"""u8), Target));
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task JsonReader_IncompleteJson_ThrowsJsonException()
    {
        await Assert.ThrowsAsync<JsonException>(() =>
            SnapFactory.Create(new Utf8JsonReader("""{"a":"""u8, isFinalBlock: false, state: default), Target));
    }

    [Test]
    public async Task Lines_AreOneElementPerLine_AndSupportLineFilters()
    {
        string received = await Received(() => SnapFactory.CreateLines(["a", "skip", "b", "c"], Target)
            .Exclude(l => l.SequenceEqual("skip"))
            .To(l => l.SequenceEqual("b")));

        await Assert.That(received).IsEqualTo("a\nb");
    }
}
