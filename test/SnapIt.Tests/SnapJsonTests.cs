using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SnapIt.Internal;

namespace SnapIt.Tests;

public record Settings(string Zone, Dictionary<string, int> Limits, int Age);

[JsonSerializable(typeof(Settings))]
public partial class SettingsContext : JsonSerializerContext;

/// <summary>JSON text, bytes and streams, sorted keys and the .json files (design.md §5.1, §7.1).</summary>
public class SnapJsonTests
{
    private const string Indented = "{\n  \"b\": 1.0,\n  \"a\": \"café\"\n}";

    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private string ReceivedPath => Path.Combine(_dir, "MyTest.Method.received.json");

    private string ExpectedPath => Path.Combine(_dir, "MyTest.Method.expected.json");

    /// <summary>Runs the snapshot (it fails because there is no expected file) and returns the received content.</summary>
    private async Task<string> Received(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllText(ReceivedPath);
    }

    private static MemoryStream Utf8Stream(string json) => new(Encoding.UTF8.GetBytes(json));

    // Inputs

    [Test]
    public async Task Text_IsIndented_AndKeepsOrderAndNumberText()
    {
        string received = await Received(() => SnapFactory.CreateJson("""{"b":1.0,"a":"café"}""", SnapJsonOptions.None, Target));

        await Assert.That(received).IsEqualTo(Indented);
    }

    [Test]
    public async Task Utf8Bytes_AreIndented_AndBomIsIgnored()
    {
        byte[] json = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("""{"b":1.0,"a":"café"}""")];

        string received = await Received(() => SnapFactory.CreateJson(json, SnapJsonOptions.None, Target));

        await Assert.That(received).IsEqualTo(Indented);
    }

    [Test]
    public async Task Memory_IsIndented_LikeASpan()
    {
        byte[] json = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("""{"b":1.0,"a":"café"}""")];

        string readOnly = await Received(() => SnapFactory.CreateJson((ReadOnlyMemory<byte>)json, SnapJsonOptions.None, Target));
        string writable = await Received(() => SnapFactory.CreateJson(json.AsMemory(), SnapJsonOptions.None, Target));

        await Assert.That(readOnly).IsEqualTo(Indented);
        await Assert.That(writable).IsEqualTo(Indented);
    }

    [Test]
    public async Task ArrayAndArraySegment_BindToTheSpanOverload()
    {
        byte[] json = Encoding.UTF8.GetBytes("""{"b":1.0,"a":"café"}""");

        string array = await Received(() => SnapFactory.CreateJson(json, SnapJsonOptions.None, Target));
        string segment = await Received(() => SnapFactory.CreateJson(new ArraySegment<byte>(json), SnapJsonOptions.None, Target));

        await Assert.That(array).IsEqualTo(Indented);
        await Assert.That(segment).IsEqualTo(Indented);
    }

    [Test]
    public async Task Sequence_IsIndented_WhenTheBomAndATokenSpanSegments()
    {
        byte[] json = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("""{"b":1.0,"a":"café"}""")];
        System.Buffers.ReadOnlySequence<byte> sequence = Segments.Split(json, 2, 6, 20);   // Inside the BOM, "b" and "café"

        string received = await Received(() => SnapFactory.CreateJson(sequence, SnapJsonOptions.None, Target));

        await Assert.That(received).IsEqualTo(Indented);
    }

    [Test]
    public async Task PipeReader_IsIndented_BomIsIgnored_AndTheReaderIsCompleted()
    {
        MemoryStream stream = new([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("""{"b":1.0,"a":"café"}""")]);
        System.IO.Pipelines.PipeReader reader = System.IO.Pipelines.PipeReader.Create(stream);   // Completing it disposes the stream

        string received = await Received(() => SnapFactory.CreateJson(reader, SnapJsonOptions.None, Target));

        await Assert.That(received).IsEqualTo(Indented);
        await Assert.That(stream.CanRead).IsFalse();
    }

    [Test]
    public async Task Stream_IsIndented_BomIsIgnored_AndTheStreamIsDisposed()
    {
        MemoryStream stream = new([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("""{"b":1.0,"a":"café"}""")]);

        string received = await Received(() => SnapFactory.CreateJson(stream, SnapJsonOptions.None, Target));

        await Assert.That(received).IsEqualTo(Indented);
        await Assert.That(stream.CanRead).IsFalse();
    }

    [Test]
    public async Task Stream_IsReadWhenTheSnapshotRuns_AndSupportsWholeAndLineOperations()
    {
        string received = await Received(() =>
            SnapFactory.CreateJson(Utf8Stream("""{"id":"x1","items":[1,2],"n":3}"""), SnapJsonOptions.None, Target)
                .From("\"items\"")
                .Replace("2", "<two>")
                .Split()
                .Exclude(Line.Contains("n")));

        await Assert.That(received).IsEqualTo("\"items\": [\n    1,\n    <two>\n  ],\n}\n");
    }

    [Test]
    public async Task MatchingExpectedJsonFile_Passes_ForEveryInput()
    {
        File.WriteAllText(ExpectedPath, Indented.Replace("\n", "\r\n") + "\r\n");
        byte[] json = Encoding.UTF8.GetBytes("""{"b":1.0,"a":"café"}""");

        await SnapFactory.CreateJson("""{"b":1.0,"a":"café"}""", SnapJsonOptions.None, Target);
        await SnapFactory.CreateJson(json, SnapJsonOptions.None, Target);
        await SnapFactory.CreateJson(new Utf8JsonReader(json), SnapJsonOptions.None, Target);
        await SnapFactory.CreateJson(new MemoryStream(json), SnapJsonOptions.None, Target);

        await Assert.That(Directory.GetFiles(_dir)).IsEquivalentTo([ExpectedPath], CollectionOrdering.Matching);
    }

    // Invalid input

    [Test]
    [Arguments("""{"a":}""")]
    [Arguments("""{"a":1} {"b":2}""")]   // Text, bytes and streams must be one value (a reader may stop after one)
    [Arguments("")]
    public async Task InvalidJson_ThrowsJsonException_AtTheCallForTextAndBytes(string json)
    {
        await Assert.That(() => { _ = SnapFactory.CreateJson(json, SnapJsonOptions.None, Target); }).Throws<JsonException>();
        await Assert.That(() => { _ = SnapFactory.CreateJson(Encoding.UTF8.GetBytes(json), SnapJsonOptions.None, Target); }).Throws<JsonException>();
        await Assert.That(() => { _ = SnapFactory.CreateJson(Encoding.UTF8.GetBytes(json).AsMemory(), SnapJsonOptions.None, Target); }).Throws<JsonException>();
        await Assert.That(() => { _ = SnapFactory.CreateJson(new System.Buffers.ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(json)), SnapJsonOptions.None, Target); }).Throws<JsonException>();
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task InvalidJson_InAPipe_ThrowsJsonException_WhenTheSnapshotRuns()
    {
        System.IO.Pipelines.PipeReader reader = System.IO.Pipelines.PipeReader.Create(Utf8Stream("""{"a":1} {"b":2}"""));
        AsyncWholeSnap snap = SnapFactory.CreateJson(reader, SnapJsonOptions.None, Target);   // Not read yet

        await Assert.ThrowsAsync<JsonException>(() => snap);
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    [Arguments("""{"a":}""")]
    [Arguments("""{"a":1} {"b":2}""")]
    public async Task InvalidJson_InAStream_ThrowsJsonException_WhenTheSnapshotRuns(string json)
    {
        MemoryStream stream = Utf8Stream(json);
        AsyncWholeSnap snap = SnapFactory.CreateJson(stream, SnapJsonOptions.None, Target);   // Not read yet

        await Assert.ThrowsAsync<JsonException>(() => snap);
        await Assert.That(stream.CanRead).IsFalse();
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task Stream_Cancelled_ThrowsOperationCanceledException()
    {
        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => SnapFactory.CreateJson(Utf8Stream("{}"), SnapJsonOptions.None, Target).WithCancellation(cts.Token));
    }

    [Test]
    public async Task NullArguments_ThrowAtOnce()
    {
        await Assert.That(() => { _ = SnapFactory.CreateJson((string)null!, SnapJsonOptions.None, Target); }).Throws<ArgumentNullException>();
        await Assert.That(() => { _ = SnapFactory.CreateJson((Stream)null!, SnapJsonOptions.None, Target); }).Throws<ArgumentNullException>();
        await Assert.That(() => { _ = SnapFactory.CreateJson((System.IO.Pipelines.PipeReader)null!, SnapJsonOptions.None, Target); }).Throws<ArgumentNullException>();
    }

    // SortKeys

    private const string Unsorted = """{"b":1.0,"a":[{"z":1,"y":"é"},3,1],"B":{"d":null,"c":true},"a":2,"_":0}""";

    // Ordinal: "B" < "_" < "a" < "b". The two "a" keep their order; the array keeps its order.
    private const string Sorted = """
        {
          "B": {
            "c": true,
            "d": null
          },
          "_": 0,
          "a": [
            {
              "y": "é",
              "z": 1
            },
            3,
            1
          ],
          "a": 2,
          "b": 1.0
        }
        """;

    [Test]
    public async Task SortKeys_SortsEveryObjectByOrdinalName_ForEveryInput()
    {
        byte[] json = Encoding.UTF8.GetBytes(Unsorted);
        string sorted = Sorted.ReplaceLineEndings("\n");

        string text = await Received(() => SnapFactory.CreateJson(Unsorted, SnapJsonOptions.SortKeys, Target));
        string bytes = await Received(() => SnapFactory.CreateJson(json, SnapJsonOptions.SortKeys, Target));
        string reader = await Received(() => SnapFactory.CreateJson(new Utf8JsonReader(json), SnapJsonOptions.SortKeys, Target));
        string stream = await Received(() => SnapFactory.CreateJson(new MemoryStream(json), SnapJsonOptions.SortKeys, Target));

        await Assert.That(text).IsEqualTo(sorted);
        await Assert.That(bytes).IsEqualTo(sorted);
        await Assert.That(reader).IsEqualTo(sorted);
        await Assert.That(stream).IsEqualTo(sorted);
    }

    [Test]
    public async Task SortKeys_SortsSerializedValues_AlsoDictionaryKeys()
    {
        Settings settings = new("東京", new() { ["write"] = 2, ["read"] = 1 }, 3);

        string unsorted = await Received(() => SnapFactory.CreateJson(settings, SettingsContext.Default.Settings, SnapJsonOptions.None, Target));
        string sorted = await Received(() => SnapFactory.CreateJson(settings, SettingsContext.Default.Settings, SnapJsonOptions.SortKeys, Target));

        await Assert.That(unsorted).IsEqualTo(
            "{\n  \"Zone\": \"東京\",\n  \"Limits\": {\n    \"write\": 2,\n    \"read\": 1\n  },\n  \"Age\": 3\n}");
        await Assert.That(sorted).IsEqualTo(
            "{\n  \"Age\": 3,\n  \"Limits\": {\n    \"read\": 1,\n    \"write\": 2\n  },\n  \"Zone\": \"東京\"\n}");
    }

    [Test]
    public async Task SortKeys_OnAPrimitiveOrArray_ChangesNothing()
    {
        string received = await Received(() => SnapFactory.CreateJson("[3,1,2]", SnapJsonOptions.SortKeys, Target));

        await Assert.That(received).IsEqualTo("[\n  3,\n  1,\n  2\n]");
    }

    // Files and names (design.md §7.1, §4)

    [Test]
    public async Task EveryJsonInput_WritesAJsonFile_AlsoAfterLineMode()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.CreateJson("{}", SnapJsonOptions.None, Target).WithCaseName("text").Split());
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.CreateJson(new Person("a", 1), PersonContext.Default.Person, SnapJsonOptions.None, Target).WithCaseName("value"));
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.CreateJson(Utf8Stream("{}"), SnapJsonOptions.None, Target).WithCaseName("stream").Split());

        await Assert.That(Directory.GetFiles(_dir).Select(path => Path.GetFileName(path))).IsEquivalentTo(
        [
            "MyTest.Method@text.received.json",
            "MyTest.Method@value.received.json",
            "MyTest.Method@stream.received.json",
        ]);
    }

    [Test]
    public async Task TextAndJsonSnapshots_WithTheSameName_Fail()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("text", Target));

        SnapshotConfigurationException? error = await Assert.ThrowsAsync<SnapshotConfigurationException>(
            () => SnapFactory.CreateJson("{}", SnapJsonOptions.None, Target));

        await Assert.That(error!.Message).Contains("both a text snapshot and a JSON snapshot");
    }

    [Test]
    public async Task Accepting_WritesTheExpectedJsonFile()
    {
        SnapshotAcceptance.Override((Requested: true, OnCi: false));   // For this test only: it follows the async flow

        await (Task)SnapFactory.CreateJson("""{"a":1}""", SnapJsonOptions.None, Target);

        await Assert.That(File.ReadAllText(ExpectedPath).TrimEnd('\n')).IsEqualTo("{\n  \"a\": 1\n}");
        await Assert.That(File.Exists(ReceivedPath)).IsFalse();
    }
}
