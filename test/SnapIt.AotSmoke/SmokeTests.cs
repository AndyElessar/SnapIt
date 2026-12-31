using System.Buffers;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SnapIt.AotSmoke;

public record Order(int Id, string Customer, decimal Total);

[JsonSerializable(typeof(Order))]
public partial class OrderContext : JsonSerializerContext;

/// <summary>The main inputs and modes, run under NativeAOT (see the project file for how to publish).</summary>
public partial class SmokeTests
{
    // Replace: a source-generated regex, and a plain one that runs on the interpreter under NativeAOT

    [System.Text.RegularExpressions.GeneratedRegex(@"\d{4}-\d{2}-\d{2}T[\d:]+")]
    private static partial System.Text.RegularExpressions.Regex Stamp { get; }

    [Test]
    public Task ReplaceGenerated() => Snap(Code).Replace(Stamp, "<stamp>");

    [Test]
    public Task ReplacePlainRegexInLines() =>
        Snap(Code).Split().Replace(new System.Text.RegularExpressions.Regex(@"\d+"), "#").Replace("Generated", "G");

    private const string Code = """
        using System;

        #region R1
        public class Generated
        {
            public string Stamp = "2026-11-26T10:00:00";
            public int Value = 42;
        }
        #endregion
        """;

    private static readonly Order Sample = new(1, "Ann", 12.5m);

    // Synchronous inputs, whole mode

    [Test]
    public Task PlainString() => Snap("plain string");

    [Test]
    public Task CharSpan() => Snap("char span".AsSpan());

    [Test]
    public Task Utf8Span() => Snap("utf-8 bytes: café"u8);

    [Test]
    // The cast says the elements are joined on purpose, so SNAP010 is not reported
    public Task Fragments() => Snap((IEnumerable<string>)new List<string> { "joined ", "from ", "fragments" });

    [Test]
    public Task Utf8Fragments()
    {
        // "é" is two bytes; split them across fragments to exercise the stateful decoder
        byte[] bytes = Encoding.UTF8.GetBytes("café");
        List<ReadOnlyMemory<byte>> fragments = [bytes.AsMemory(0, 4), bytes.AsMemory(4)];
        return Snap(fragments);
    }

    [Test]
    public Task RecordToString() => Snap(Sample);

    // An exception (design.md §5.6): no stack trace, although the exception was thrown
    [Test]
    public Task ThrownException()
    {
        try
        {
            try
            {
                throw new FormatException("The id 'x1' is not a number");
            }
            catch (FormatException inner)
            {
                throw new InvalidOperationException("The order cannot be loaded", inner);
            }
        }
        catch (InvalidOperationException error)
        {
            return Snap(error);
        }
    }

    [Test]
    public Task Json() => SnapJson(Sample, OrderContext.Default.Order);

    [Test]
    public Task JsonSorted() => SnapJson(Sample, OrderContext.Default.Order, SnapJsonOptions.SortKeys);

    [Test]
    public Task JsonText() => SnapJson("""{"id":1,"tags":["a","b"],"price":12.50}""");

    [Test]
    public Task JsonStream() => SnapJson(new MemoryStream("""{"id":1,"tags":["a","b"]}"""u8.ToArray()));

    [Test]
    public Task Writer() => Snap(Sample, (w, v) => w.Write($"#{v.Id} {v.Customer}: {v.Total}"));

    [Test]
    public Task BinaryWriter() => SnapBinary(Sample, (w, v) => w.Write(Encoding.UTF8.GetBytes($"{v.Id}\0{v.Customer}")));

    [Test]
    public Task BinaryStream() => SnapBinary(new MemoryStream([0, 1, 2, 255]));

    [Test]
    public Task AsyncWriter() => Snap(Sample, async (w, v, ct) =>
    {
        await w.WriteAsync($"#{v.Id} {v.Customer}: ".AsMemory(), ct);
        await Task.Yield();
        await w.WriteAsync($"{v.Total}");
    });

    [Test]
    public Task AsyncBinaryWriter() =>
        SnapBinary(Sample, (s, v, ct) => JsonSerializer.SerializeAsync(s, v, OrderContext.Default.Order, ct)).WithExtension("json");

    [Test]
    public Task BinaryAsyncFragments() => SnapBinary(AsyncBytes());

    private static async IAsyncEnumerable<ReadOnlyMemory<byte>> AsyncBytes()
    {
        yield return new byte[] { 0, 1 };
        await Task.Yield();
        yield return new byte[] { 2, 255 };
    }

    [Test]
    public Task JsonPipeReader() =>
        SnapJson(PipeReader.Create(new ReadOnlySequence<byte>("""{"b":1,"a":"pipe"}"""u8.ToArray())), SnapJsonOptions.SortKeys);

    [Test]
    public Task Interpolated()
    {
        decimal total = 12.5m;
        return Snap($"total={total,8:F2} on {new DateTime(2026, 11, 27):d}");
    }

    [Test]
    public Task Utf8Sequence()
    {
        // "é" is two bytes; split them across segments to exercise the stateful decoder
        byte[] bytes = Encoding.UTF8.GetBytes("sequence: café");
        Segment first = new(bytes.AsMemory(0, 14), 0);
        Segment last = new(bytes.AsMemory(14), 14);
        first.SetNext(last);
        return Snap(new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length));
    }

    [Test]
    public Task JsonReader() => SnapJson(new Utf8JsonReader("""{"id":1,"tags":["a","b"],"price":12.50}"""u8));

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory, long runningIndex)
        {
            Memory = memory;
            RunningIndex = runningIndex;
        }

        public void SetNext(Segment next) => Next = next;
    }

    [Test]
    public Task IndexFilter() =>
        Snap("<head>noise</head><body>kept</body>")
            .FromIndex(s => s.IndexOf("<body>"))
            .To("</body>");

    // Argument values are read from TUnit at run time

    [Test]
    [Arguments("a", 1)]
    [Arguments("b", 2.5)]
    public Task Parameterized(string text, double number) => Snap($"{text} {number}");

    // Line mode

    [Test]
    public Task LineFilters() =>
        Snap(Code)
            .Split()
            .Exclude(l => l.Contains("Stamp", StringComparison.Ordinal))
            .From(l => l.Contains("#region R1", StringComparison.Ordinal))
            .To(l => l.Contains("#endregion", StringComparison.Ordinal));

    [Test]
    public Task Lines() => SnapLines(["first", "second", "third"]).Exclude(Line.Is("second"));

    [Test]
    public Task Utf16StreamIncludedLines() =>
        Snap(new MemoryStream(Encoding.Unicode.GetBytes("keep: café\ndrop\nkeep: 中文")), Encoding.Unicode)
            .Split()
            .Include(Line.StartsWith("keep"));

    // The GUID regex is source-generated in SnapIt itself
    [Test]
    public Task ScrubGuids() =>
        Snap("a 3f2504e0-4f89-11d3-9a0c-0305e82c3301\nb 9b2e1c7a-0000-4000-8000-0305e82c3302\nc 3F2504E0-4F89-11D3-9A0C-0305E82C3301")
            .Split()
            .Replace(Replacement.Guids, new Replacement("a", "A"))
            .Exclude(Line.StartsWith("b"));

    // The date-time regex is source-generated in SnapIt itself
    [Test]
    public Task ScrubDateTimes() =>
        Snap($"a {DateTime.UtcNow:O}\nb 2026-12-31T18:48:11+08:00\nc 2026-12-31T18:48:11+08:00")
            .Split()
            .Replace(Replacement.DateTimes);

    // Asynchronous inputs

    private static async IAsyncEnumerable<string> StreamTokens()
    {
        foreach (string token in new[] { "async ", "tokens ", "arrive" })
        {
            await Task.Yield();
            yield return token;
        }
    }

    [Test]
    public Task AsyncFragments() => Snap(StreamTokens());

    [Test]
    public Task AsyncLines() => SnapLines(StreamTokens()).Exclude(l => l.StartsWith("tokens"));

    [Test]
    public Task StreamLines() =>
        Snap(new MemoryStream(Encoding.UTF8.GetBytes("header\r\nkeep 1\r\nnoise\r\nkeep 2\r\nfooter")))
            .Split()
            .Exclude(l => l.StartsWith("noise"))
            .From(l => l.StartsWith("keep"))
            .To(l => l.SequenceEqual("keep 2"));

    [Test]
    public Task PipeReaderMarkers() =>
        Snap(PipeReader.Create(new ReadOnlySequence<byte>("""{"total":2,"items":[{"id":1}],"next":null}"""u8.ToArray())))
            .From("\"items\"")
            .To("]");

    [Test]
    public async Task TextReaderSource(CancellationToken cancellationToken)
    {
        using StringReader reader = new("from a text reader");

        await Snap(reader).WithCancellation(cancellationToken);
    }

    // String markers on a streamed source

    [Test]
    public Task StreamedMarkers() =>
        Snap(new MemoryStream(Encoding.UTF8.GetBytes("""{"total":2,"items":[{"id":1},{"id":2}],"next":null}""")))
            .From("\"items\"")
            .To("]");

    // Failure path: the exception must surface as a faulted Task

    [Test]
    public async Task MissingMarkerFails()
    {
        await Assert.ThrowsAsync<SnapshotFilterException>(
            async () => await Snap("no marker here").Split().From(l => l.StartsWith("missing")));
    }
}
