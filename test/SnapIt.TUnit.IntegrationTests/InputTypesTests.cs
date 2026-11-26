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
    public Task Fragments() => Snap(new List<string> { "streamed ", "tokens ", "joined" });

    [Test]
    public Task RecordToString() => Snap(Sample);

    [Test]
    public Task Json() => Snap(Sample, OrderContext.Default.Order);

    [Test]
    public Task Lines() => SnapLines(["first", "second", "third"]).Exclude(l => l.SequenceEqual("second"));
}
