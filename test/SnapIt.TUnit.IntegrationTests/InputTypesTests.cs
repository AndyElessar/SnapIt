using System.Buffers;
using System.Globalization;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace SnapIt.TUnit.IntegrationTests;

public record Order(int Id, string Customer, decimal Total);

[JsonSerializable(typeof(Order))]
public partial class OrderContext : JsonSerializerContext;

/// <summary>Each supported input, end to end through the generator (design.md §5).</summary>
public class InputTypesTests
{
    private static readonly Order Sample = new(1, "Ann", 12.5m);

    [Test]
    public Task Utf8() => Snap("utf-8 bytes"u8);

    [Test]
    // A byte[] must bind to the ReadOnlySpan<byte> overload, not to Snap(object?)
    public Task Utf8Array() => Snap(Encoding.UTF8.GetBytes("utf-8 array: café"));

    [Test]
    // A Memory<byte> must bind to the ReadOnlyMemory<byte> overload, not to Snap(object?)
    public Task Utf8Memory() => Snap(Encoding.UTF8.GetBytes("utf-8 memory: café").AsMemory());

    [Test]
    // An ArraySegment<byte> converts to a span and to a memory; the span overload has priority
    public Task Utf8ArraySegment() => Snap(new ArraySegment<byte>(Encoding.UTF8.GetBytes("skip|utf-8 segment: café"), 5, 20));

    [Test]
    public Task Latin1ArraySegment() =>
        Snap(new ArraySegment<byte>(Encoding.Latin1.GetBytes("skip|Latin-1 segment: École"), 5, 22), Encoding.Latin1);

    [Test]
    // The cast says the elements are joined on purpose, so SNAP010 is not reported
    public Task Fragments() => Snap((IEnumerable<string>)new List<string> { "streamed ", "tokens ", "joined" });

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
    public Task JsonBytesSorted() => SnapJson("""{"b":1,"a":{"d":2,"c":3}}"""u8, SnapJsonOptions.SortKeys);

    [Test]
    public Task JsonStream() => SnapJson(new MemoryStream("""{"id":1,"tags":["a","b"]}"""u8.ToArray()));

    [Test]
    public Task JsonMemory() => SnapJson("""{"id":1,"from":"memory"}"""u8.ToArray().AsMemory());

    [Test]
    // An ArraySegment<byte> converts to a span and to a memory; the span overload has priority
    public Task JsonArraySegment() => SnapJson(new ArraySegment<byte>("""{"id":1,"from":"segment"}"""u8.ToArray()));

    [Test]
    public Task JsonSequence() => SnapJson(new ReadOnlySequence<byte>("""{"id":1,"from":"sequence"}"""u8.ToArray()));

    [Test]
    public Task JsonPipeReader() =>
        SnapJson(PipeReader.Create(new ReadOnlySequence<byte>("""{"b":1,"a":"pipe"}"""u8.ToArray())), SnapJsonOptions.SortKeys);

    // The README's way to leave out a property: a modifier on the resolver, no SnapIt API
    private static readonly JsonSerializerOptions WithoutTotal = new()
    {
        TypeInfoResolver = OrderContext.Default.WithAddedModifier(static typeInfo =>
        {
            if (typeInfo.Type != typeof(Order))
            {
                return;
            }

            foreach (JsonPropertyInfo property in typeInfo.Properties)
            {
                if (property.Name == "Total")
                {
                    property.ShouldSerialize = static (_, _) => false;
                }
            }
        }),
    };

    [Test]
    public Task JsonWithModifier() => SnapJson(Sample, (JsonTypeInfo<Order>)WithoutTotal.GetTypeInfo(typeof(Order)));

    [Test]
    public Task Lines() => SnapLines(["first", "second", "third"]).Exclude(l => l.SequenceEqual("second"));

    [Test]
    public Task InterpolatedUnderGermanCulture()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            decimal total = 12.5m;
            return Snap($"total={total} on {new DateTime(2026, 11, 27):d}, record: {Sample}");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Test]
    public Task Utf8Sequence() => Snap(new ReadOnlySequence<byte>("utf-8 sequence: café"u8.ToArray()));

    // Another encoding (design.md §5.5): É is one byte (C9) in Latin-1, which is not valid UTF-8

    [Test]
    public Task Latin1Bytes() => Snap(Encoding.Latin1.GetBytes("Latin-1 bytes: École"), Encoding.Latin1);

    [Test]
    public Task Utf16StreamLines() =>
        Snap(new MemoryStream(Encoding.Unicode.GetBytes("keep: École\r\ndrop\r\nkeep: 中文")), Encoding.Unicode)
            .Split()
            .Include(Line.StartsWith("keep"));

    [Test]
    public Task JsonReader() => SnapJson(new Utf8JsonReader("""{"id":1,"tags":["a","b"],"price":12.50}"""u8));

    // Binary inputs (design.md §6.4)

    [Test]
    public Task BinaryMemory() => SnapBinary(new byte[] { 0, 1, 2, 255 }.AsMemory());

    [Test]
    // An ArraySegment<byte> converts to a span and to a memory; the span overload has priority
    public Task BinaryArraySegment() => SnapBinary(new ArraySegment<byte>([9, 0, 1, 2, 255], 1, 4));

    [Test]
    public Task BinaryFragments() => SnapBinary(new List<ReadOnlyMemory<byte>> { new byte[] { 0, 1 }, new byte[] { 2, 255 } });

    [Test]
    public Task BinaryAsyncFragments() => SnapBinary(AsyncBytes());

    [Test]
    public Task BinaryPipeReader() => SnapBinary(PipeReader.Create(new ReadOnlySequence<byte>([0, 1, 2, 255])));

    private static async IAsyncEnumerable<ReadOnlyMemory<byte>> AsyncBytes()
    {
        yield return new byte[] { 0, 1 };
        await Task.Yield();
        yield return new byte[] { 2, 255 };
    }

    // WithExtension (design.md §7.1): the files are *.expected.xml and *.expected.msgpack

    [Test]
    public Task XmlExtension() => Snap("<order id=\"1\">\n  <total>12.5</total>\n</order>").WithExtension("xml");

    [Test]
    public Task BinaryExtension() => SnapBinary(new byte[] { 0x93, 1, 0xA3, 0x41, 0x6E, 0x6E, 0 }).WithExtension(".msgpack");

    // Asynchronous writers (design.md §5.4, §6.4): the lambda has a CancellationToken parameter

    [Test]
    public Task AsyncWriter() => Snap(Sample, async (w, v, ct) =>
    {
        await w.WriteLineAsync($"order {v.Id} for {v.Customer}".AsMemory(), ct);
        await Task.Yield();
        await w.WriteAsync($"total {v.Total}");   // Invariant culture, also after an await
    });

    [Test]
    // OrderContext comes from another source generator, so SnapIt's generator picks the overload
    // from the three parameters of the lambda
    public Task AsyncBinaryWriter() =>
        SnapBinary(Sample, (s, v, ct) => JsonSerializer.SerializeAsync(s, v, OrderContext.Default.Order, ct)).WithExtension("json");

    [Test]
    public Task PipeReaderLines() =>
        Snap(PipeReader.Create(new ReadOnlySequence<byte>("first\r\nnoise\r\nlast"u8.ToArray())))
            .Split()
            .Exclude(l => l.SequenceEqual("noise"));
}
