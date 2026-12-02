using MessagePack;

namespace SnapIt.TUnit.IntegrationTests;

[MessagePackObject]
public record Shipment([property: Key(0)] int Id, [property: Key(1)] string Customer, [property: Key(2)] double Weight);

/// <summary>A serializer SnapIt does not know, through a custom writer (design.md §5.4).</summary>
public class MessagePackTests
{
    private static readonly Shipment Sample = new(1, "Ann", 12.5);

    /// <summary>One writer shared by several tests.</summary>
    private static readonly SnapWriter<Shipment> Json = (w, v) => MessagePackSerializer.SerializeToJson(w, v);

    [Test]
    public Task WriterLambda() => Snap(Sample, (w, v) => MessagePackSerializer.SerializeToJson(w, v));

    [Test]
    public Task SharedWriter() => Snap(Sample with { Id = 2 }, Json).Replace("Ann", "<customer>");
}
