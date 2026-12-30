using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SnapIt.Internal;

namespace SnapIt.Tests;

public record Person(string Name, int Age);

public record Price(decimal Amount);

/// <summary>An exception with its own text, a generic type, and a message that is formatted when it is read.</summary>
public class PriceError<T>(decimal amount) : Exception
{
    public override string Message => $"The price {amount} is too high";

    public override string ToString() => "the text of ToString";
}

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
        return File.ReadAllText(Directory.GetFiles(_dir).Single());   // .txt, or .json for the JSON inputs
    }

    private const SnapJsonOptions NoOptions = SnapJsonOptions.None;

    [Test]
    public async Task Utf8Bytes_AreDecoded_AndBomIsIgnored()
    {
        byte[] bytes = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("中文 text")];

        string received = await Received(() => SnapFactory.Create((ReadOnlySpan<byte>)bytes, Target));

        await Assert.That(received).IsEqualTo("中文 text");
    }

    [Test]
    public async Task Utf8Memory_IsDecoded_AndBomIsIgnored()
    {
        ReadOnlyMemory<byte> memory = (byte[])[.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("中文 text")];

        string received = await Received(() => SnapFactory.Create(memory, Target));

        await Assert.That(received).IsEqualTo("中文 text");
    }

    [Test]
    public async Task ArrayAndArraySegment_BindToTheSpanOverloads()
    {
        byte[] utf8 = Encoding.UTF8.GetBytes("xx中文 text");
        byte[] latin1 = Encoding.Latin1.GetBytes("xxÉcole");

        string array = await Received(() => SnapFactory.Create(utf8, Target));
        string segment = await Received(() => SnapFactory.Create(new ArraySegment<byte>(utf8, 2, utf8.Length - 2), Target));
        string encoded = await Received(() => SnapFactory.Create(new ArraySegment<byte>(latin1, 2, latin1.Length - 2), Encoding.Latin1, Target));

        await Assert.That(array).IsEqualTo("xx中文 text");
        await Assert.That(segment).IsEqualTo("中文 text");
        await Assert.That(encoded).IsEqualTo("École");
    }

    [Test]
    public async Task Memory_WithEncoding_IsDecoded()
    {
        ReadOnlyMemory<byte> memory = Encoding.Latin1.GetBytes("École");

        string received = await Received(() => SnapFactory.Create(memory, Encoding.Latin1, Target));

        await Assert.That(received).IsEqualTo("École");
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

    // Culture (design.md §5.3): the tests run under de-DE, where 12.5 is written "12,5".
    // CurrentCulture is stored in an AsyncLocal of the ExecutionContext, and an async method restores
    // its caller's ExecutionContext when it returns. So setting it in these async tests needs no
    // try/finally: it does not leak to TUnit or to tests that run in parallel. A synchronous test
    // method must restore it itself (see InterpolatedUnderGermanCulture in the integration tests).
    // For the same reason, a test that checks whether SnapIt restores the culture must read it in
    // the lambda, right after the call: back in the test it is restored anyway.

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    [Test]
    public async Task Object_UsesInvariantCulture_AndRestoresTheCulture()
    {
        CultureInfo.CurrentCulture = German;

        CultureInfo? afterTheCall = null;

        string received = await Received(() =>
        {
            WholeSnap snap = SnapFactory.Create((object)new Price(12.5m), Target);
            afterTheCall = CultureInfo.CurrentCulture;
            return snap;
        });

        await Assert.That(received).IsEqualTo("Price { Amount = 12.5 }");
        await Assert.That(afterTheCall).IsEqualTo(German);
    }

    [Test]
    public async Task Interpolated_UsesInvariantCulture()
    {
        CultureInfo.CurrentCulture = German;
        double value = 12.5;
        DateTime date = new(2026, 11, 27);

        Price price = new(12.5m);
        object boxed = new Price(1.5m);
        CultureInfo? afterTheCall = null;

        string received = await Received(() =>
        {
            WholeSnap snap = SnapFactory.Create($"{value} {date} {price} {boxed}", Target);
            afterTheCall = CultureInfo.CurrentCulture;
            return snap;
        });

        // Records are not IFormattable: their ToString must run with the invariant culture too
        await Assert.That(received).IsEqualTo("12.5 11/27/2026 00:00:00 Price { Amount = 12.5 } Price { Amount = 1.5 }");
        await Assert.That(afterTheCall).IsEqualTo(German);
    }

    [Test]
    public async Task Interpolated_SupportsAlignmentAndFormat()
    {
        CultureInfo.CurrentCulture = German;
        double value = 12.5;

        string received = await Received(() => SnapFactory.Create($"[{value,6:F2}] [{value,-6:F1}]", Target));

        await Assert.That(received).IsEqualTo("[ 12.50] [12.5  ]");
    }

    [Test]
    public async Task Interpolated_SupportsSpanAndNullHoles()
    {
        string? text = null;
        object? value = null;

        string received = await Received(() => SnapFactory.Create($"<{"span".AsSpan()}|{text}|{value}>", Target));

        await Assert.That(received).IsEqualTo("<span||>");
    }

    [Test]
    public async Task NullObject_IsTheTextNull()
    {
        string received = await Received(() => SnapFactory.Create((object?)null, Target));

        await Assert.That(received).IsEqualTo("null");
    }

    // Exceptions (design.md §5.6): the type, the message and the inner exceptions

    [Test]
    public async Task Exception_IsTheTypeAndTheMessage_WithoutTheStackTrace()
    {
        Exception thrown = Assert.Throws<InvalidOperationException>(() => throw new InvalidOperationException("The order is closed"));

        string received = await Received(() => SnapFactory.Create(thrown, Target));

        await Assert.That(thrown.StackTrace).IsNotNull();
        await Assert.That(received).IsEqualTo("System.InvalidOperationException: The order is closed");
    }

    [Test]
    public async Task Exception_HasItsInnerExceptions_EachLevelDeeper()
    {
        Exception error = new InvalidOperationException("outer", new ArgumentException("middle", "id", new FormatException("inner")));

        string received = await Received(() => SnapFactory.Create(error, Target));

        await Assert.That(received).IsEqualTo(
            "System.InvalidOperationException: outer\n" +
            "  ---> System.ArgumentException: middle (Parameter 'id')\n" +
            "    ---> System.FormatException: inner");
    }

    [Test]
    public async Task AggregateException_HasAllItsInnerExceptions_InOrder()
    {
        Exception error = new AggregateException(
            "several",
            new InvalidOperationException("a", new ArgumentException("deep")),
            new IOException("b"));

        string received = await Received(() => SnapFactory.Create(error, Target));

        await Assert.That(received).IsEqualTo(
            "System.AggregateException: several (a) (b)\n" +
            "  ---> System.InvalidOperationException: a\n" +
            "    ---> System.ArgumentException: deep\n" +
            "  ---> System.IO.IOException: b");
    }

    [Test]
    public async Task Exception_MessageWithSeveralLines_IsIndentedBelowTheTypeName_WithOneLineEnding()
    {
        Exception error = new InvalidOperationException("first\r\nsecond", new IOException("third\rfourth\nfifth"));

        string received = await Received(() => SnapFactory.Create(error, Target));

        await Assert.That(received).IsEqualTo(
            "System.InvalidOperationException: first\n" +
            "second\n" +
            "  ---> System.IO.IOException: third\n" +
            "       fourth\n" +
            "       fifth");
    }

    [Test]
    public async Task Exception_EmptyLineOfAMessage_HasNoIndent()
    {
        Exception error = new InvalidOperationException("outer", new IOException("first\n\nthird\r\n", new FormatException("inner")));

        string received = await Received(() => SnapFactory.Create(error, Target));

        await Assert.That(received).IsEqualTo(
            "System.InvalidOperationException: outer\n" +
            "  ---> System.IO.IOException: first\n" +
            "\n" +
            "       third\n" +
            "\n" +
            "    ---> System.FormatException: inner");
    }

    /// <summary>The example of design.md §5.6. The message of an AggregateException has the messages of its inner exceptions.</summary>
    [Test]
    public async Task AggregateException_InsideAnother_AndWithoutInnerExceptions()
    {
        Exception error = new AggregateException(
            new InvalidOperationException("a", new ArgumentException("first line\nsecond line")),
            new AggregateException("nested", new IOException("b")),
            new AggregateException("empty"));

        string received = await Received(() => SnapFactory.Create(error, Target));

        await Assert.That(received).IsEqualTo(
            "System.AggregateException: One or more errors occurred. (a) (nested (b)) (empty)\n" +
            "  ---> System.InvalidOperationException: a\n" +
            "    ---> System.ArgumentException: first line\n" +
            "         second line\n" +
            "  ---> System.AggregateException: nested (b)\n" +
            "    ---> System.IO.IOException: b\n" +
            "  ---> System.AggregateException: empty");
    }

    [Test]
    public async Task Exception_WithoutMessage_IsTheTypeOnly()
    {
        string received = await Received(() => SnapFactory.Create(new InvalidOperationException(""), Target));

        await Assert.That(received).IsEqualTo("System.InvalidOperationException");
    }

    [Test]
    public async Task Exception_IgnoresItsToString_AndNamesAGenericTypeWithoutTheAssembly()
    {
        CultureInfo.CurrentCulture = German;

        string received = await Received(() => SnapFactory.Create(new PriceError<int>(12.5m), Target));

        await Assert.That(received).IsEqualTo("SnapIt.Tests.PriceError`1[System.Int32]: The price 12.5 is too high");
    }

    [Test]
    public async Task ExceptionAsObject_UsesToString()
    {
        string received = await Received(() => SnapFactory.Create((object)new PriceError<int>(1), Target));

        await Assert.That(received).IsEqualTo("the text of ToString");
    }

    [Test]
    public async Task NullException_IsTheTextNull()
    {
        string received = await Received(() => SnapFactory.Create((Exception?)null, Target));

        await Assert.That(received).IsEqualTo("null");
    }

    [Test]
    public async Task Json_IsIndented_AndKeepsNonAsciiText()
    {
        string received = await Received(() => SnapFactory.CreateJson(new Person("安", 30), PersonContext.Default.Person, NoOptions, Target));

        await Assert.That(received).IsEqualTo("""
            {
              "Name": "安",
              "Age": 30
            }
            """.ReplaceLineEndings("\n"));
    }

    [Test]
    public async Task Json_UsesLfOnEveryOs_SoMarkersSeeTheSameText()
    {
        // FromIndex sees the content before line endings are normalized
        string received = await Received(() =>
            SnapFactory.CreateJson(new Person("安", 30), PersonContext.Default.Person, NoOptions, Target)
                .FromIndex(json => json.IndexOf(",\n  \"Age\"")));
        File.Delete(Directory.GetFiles(_dir).Single());
        string fromReader = await Received(() =>
            SnapFactory.CreateJson(new Utf8JsonReader("""{"a":1,"b":2}"""u8), NoOptions, Target)
                .FromIndex(json => json.IndexOf(",\n  \"b\"")));

        await Assert.That(received).IsEqualTo(",\n  \"Age\": 30\n}");
        await Assert.That(fromReader).IsEqualTo(",\n  \"b\": 2\n}");
    }

    // Custom writers (design.md §5.4)

    [Test]
    public async Task Writer_WritesTheValue()
    {
        string received = await Received(() =>
            SnapFactory.Create(new Person("Ann", 30), (w, p) => w.Write($"{p.Name}:{p.Age}"), Target));

        await Assert.That(received).IsEqualTo("Ann:30");
    }

    [Test]
    public async Task Writer_UsesInvariantCulture_AndRestoresTheCulture()
    {
        CultureInfo.CurrentCulture = German;

        CultureInfo? afterTheCall = null;

        // Write(double) uses the writer's FormatProvider; ToString() and the record read CurrentCulture
        string received = await Received(() =>
        {
            WholeSnap snap = SnapFactory.Create(
                12.5,
                (w, v) =>
                {
                    w.Write(v);
                    w.Write(' ');
                    w.Write(v.ToString());
                    w.Write(' ');
                    w.Write(new Price(1.5m));
                },
                Target);
            afterTheCall = CultureInfo.CurrentCulture;
            return snap;
        });

        await Assert.That(received).IsEqualTo("12.5 12.5 Price { Amount = 1.5 }");
        await Assert.That(afterTheCall).IsEqualTo(German);
    }

    [Test]
    public async Task Writer_Exception_IsThrownBySnap_Unwrapped_AndTheCultureIsRestored()
    {
        CultureInfo.CurrentCulture = German;
        InvalidOperationException error = new("boom");
        Exception? thrown = null;

        try
        {
            _ = SnapFactory.Create(1, (_, _) => throw error, Target);
        }
        catch (Exception ex)
        {
            thrown = ex;
        }

        await Assert.That(thrown).IsSameReferenceAs(error);
        await Assert.That(CultureInfo.CurrentCulture).IsEqualTo(German);
    }

    [Test]
    public async Task Writer_Null_ThrowsAtOnce()
    {
        await Assert.That(() => { _ = SnapFactory.Create(1, (SnapWriter<int>)null!, Target); }).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task Writer_GetsANullValueAsIs()
    {
        string received = await Received(() =>
            SnapFactory.Create((Person?)null, (w, p) => w.Write(p is null ? "no person" : p.Name), Target));

        await Assert.That(received).IsEqualTo("no person");
    }

    [Test]
    public async Task Writer_ThatWritesNothing_IsAnEmptySnapshot()
    {
        string received = await Received(() => SnapFactory.Create(1, (_, _) => { }, Target));

        await Assert.That(received).IsEqualTo("");
    }

    [Test]
    public async Task Writer_Result_SupportsLineModeAndReplace()
    {
        string received = await Received(() =>
            SnapFactory.Create(new Person("Ann", 30), (w, p) => w.Write($"name={p.Name}\r\nskip\r\nage={p.Age}"), Target)
                .Replace("Ann", "<name>")
                .Split()
                .Exclude(l => l.SequenceEqual("skip")));

        await Assert.That(received).IsEqualTo("name=<name>\nage=30\n");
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

        string received = await Received(() => SnapFactory.CreateJson(new Utf8JsonReader(json), NoOptions, Target));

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
        string received = await Received(() => SnapFactory.CreateJson(ReaderAt(SmallJson, reads), NoOptions, Target));

        await Assert.That(received).IsEqualTo("[\n  1,\n  2\n]");
    }

    [Test]
    public async Task JsonReader_OnPrimitive_ReadsOnlyThatValue()
    {
        string received = await Received(() => SnapFactory.CreateJson(ReaderAt(SmallJson, 3), NoOptions, Target));

        await Assert.That(received).IsEqualTo("1");
    }

    [Test]
    public async Task JsonReader_OnStartObject_ReadsTheWholeObject()
    {
        string received = await Received(() => SnapFactory.CreateJson(ReaderAt(SmallJson, 1), NoOptions, Target));

        await Assert.That(received).IsEqualTo("{\n  \"id\": 1,\n  \"items\": [\n    1,\n    2\n  ],\n  \"name\": \"x\"\n}");
    }

    [Test]
    public async Task JsonReader_ReadsOnlyOneValue_AndIgnoresTheRest()
    {
        string received = await Received(() => SnapFactory.CreateJson(new Utf8JsonReader("""{"a":1} not json"""u8), NoOptions, Target));

        await Assert.That(received).IsEqualTo("{\n  \"a\": 1\n}");
    }

    [Test]
    public async Task JsonReader_OverMultiSegmentSequence()
    {
        ReadOnlySequence<byte> sequence = Segments.Split(Encoding.UTF8.GetBytes("""{"name":"中文"}"""), 3, 11);

        string received = await Received(() => SnapFactory.CreateJson(new Utf8JsonReader(sequence), NoOptions, Target));

        await Assert.That(received).IsEqualTo("{\n  \"name\": \"中文\"\n}");
    }

    [Test]
    public async Task JsonReader_InvalidJson_ThrowsJsonException()
    {
        await Assert.ThrowsAsync<JsonException>(() => SnapFactory.CreateJson(new Utf8JsonReader("""{"a":}"""u8), NoOptions, Target));
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task JsonReader_IncompleteJson_ThrowsJsonException()
    {
        await Assert.ThrowsAsync<JsonException>(() =>
            SnapFactory.CreateJson(new Utf8JsonReader("""{"a":"""u8, isFinalBlock: false, state: default), NoOptions, Target));
    }

    [Test]
    public async Task Json_LargerThanTheFirstPooledBuffer_IsComplete()
    {
        // About 180K chars of output: the pooled buffer grows several times (design.md §5.1)
        int[] numbers = [.. Enumerable.Range(0, 20_000)];
        byte[] json = Encoding.UTF8.GetBytes($"[{string.Join(',', numbers)}]");

        string received = await Received(() => SnapFactory.CreateJson(new Utf8JsonReader(json), NoOptions, Target));

        await Assert.That(received).IsEqualTo($"[\n  {string.Join(",\n  ", numbers)}\n]");
    }

    [Test]
    public async Task PooledBufferWriter_KeepsWhatWasWritten_WhenItGrows()
    {
        byte[] expected = new byte[300_000];
        Random.Shared.NextBytes(expected);

        using PooledBufferWriter writer = new();
        for (int offset = 0; offset < expected.Length;)
        {
            // Small writes without a size hint, and one that is larger than the whole buffer
            int count = offset == 5_000 ? 100_000 : Math.Min(1_000, expected.Length - offset);
            Span<byte> span = offset % 2_000 == 0 ? writer.GetSpan(count) : writer.GetMemory(count).Span;
            expected.AsSpan(offset, count).CopyTo(span);
            writer.Advance(count);
            offset += count;
        }

        await Assert.That(writer.WrittenSpan.SequenceEqual(expected)).IsTrue();
    }

    [Test]
    public async Task Lines_AreOneElementPerLine_AndSupportLineFilters()
    {
        string received = await Received(() => SnapFactory.CreateLines(["a", "skip", "b", "c"], Target)
            .Exclude(l => l.SequenceEqual("skip"))
            .To(l => l.SequenceEqual("b")));

        await Assert.That(received).IsEqualTo("a\nb\n");
    }

    public static IEnumerable<Func<(string?[] Elements, string Received)>> LineElements() =>
    [
        () => ([], ""),
        () => ([""], "\n"),                      // An empty element is an empty line
        () => (["", ""], "\n\n"),
        () => (["a", ""], "a\n\n"),              // Also when it is the last element
        () => (["", "a"], "\na\n"),
        () => (["a", "", "b"], "a\n\nb\n"),
        () => (["a\nb", "c"], "a\nb\nc\n"),      // An element is cut at every \n
        () => (["a\n"], "a\n\n"),                // Nothing is dropped: "a" and an empty line
        () => (["a\n", "b"], "a\n\nb\n"),
        () => (["\n"], "\n\n"),
        () => (["a", null, "b"], "a\n\nb\n"),    // null is an empty line
    ];

    private static async IAsyncEnumerable<string> ProduceLines(string?[] elements)
    {
        foreach (string? element in elements)
        {
            await Task.Yield();
            yield return element!;
        }
    }

    /// <summary>Each element is one line, and no element is dropped (design.md §5). Every line ends with \n (design.md §6.2).</summary>
    [Test]
    [MethodDataSource(nameof(LineElements))]
    public async Task Lines_AreOneElementPerLine_AlsoEmptyElements(string?[] elements, string received)
    {
        string lines = await Received(() => SnapFactory.CreateLines(elements!, Target));
        File.Delete(Target.ReceivedPath);

        string asyncLines = await Received(() => SnapFactory.CreateLines(ProduceLines(elements), Target));

        await Assert.That(lines).IsEqualTo(received);
        await Assert.That(asyncLines).IsEqualTo(received);
    }

    [Test]
    public async Task Lines_WithAnEmptyLastElement_DoNotMatchTheLinesWithoutIt()
    {
        File.WriteAllText(Target.ExpectedPath, "a\n");

        await SnapFactory.CreateLines(["a"], Target);
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.CreateLines(["a", ""], Target));
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.CreateLines(ProduceLines(["a", ""]), Target));
    }

    [Test]
    public async Task Lines_AreReadWhenSnapLinesIsCalled()
    {
        List<string> elements = ["a"];

        string received = await Received(() =>
        {
            LineSnap snap = SnapFactory.CreateLines(elements, Target);
            elements.Add("added later");
            return snap;
        });

        await Assert.That(received).IsEqualTo("a\n");
    }

    [Test]
    public async Task Lines_StopAtTo_AlsoInsideAnElement()
    {
        string received = await Received(() => SnapFactory.CreateLines(["a\nend\nb", "c"], Target).To(l => l.SequenceEqual("end")));

        await Assert.That(received).IsEqualTo("a\nend\n");
    }
}
