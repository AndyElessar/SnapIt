using System.Buffers;
using System.Globalization;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Serialization;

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
    // The cast says the elements are joined on purpose, so SNAP010 is not reported
    public Task Fragments() => Snap((IEnumerable<string>)new List<string> { "streamed ", "tokens ", "joined" });

    [Test]
    public Task RecordToString() => Snap(Sample);

    [Test]
    public Task Json() => Snap(Sample, OrderContext.Default.Order);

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

    [Test]
    public Task JsonReader() => Snap(new Utf8JsonReader("""{"id":1,"tags":["a","b"],"price":12.50}"""u8));

    [Test]
    public Task PipeReaderLines() =>
        Snap(PipeReader.Create(new ReadOnlySequence<byte>("first\r\nnoise\r\nlast"u8.ToArray())))
            .Split()
            .Exclude(l => l.SequenceEqual("noise"));
}
