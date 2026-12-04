using MessagePack;

namespace SnapIt.TUnit.IntegrationTests;

[MessagePackObject]
public record Shipment([property: Key(0)] int Id, [property: Key(1)] string Customer, [property: Key(2)] double Weight);

/// <summary>A serializer SnapIt does not know, snapshotted as bytes (design.md §6.4).</summary>
public class MessagePackTests
{
    private static readonly Shipment Sample = new(1, "Ann", 12.5);

    [Test]
    public Task Binary() => SnapBinary(Sample, (w, v) => MessagePackSerializer.Serialize(w, v));

    [Test]
    public Task BinaryBytes() => SnapBinary(MessagePackSerializer.Serialize(Sample));

    [Test]
    public async Task BinaryStream(CancellationToken cancellationToken)
    {
        MemoryStream stream = new();
        await MessagePackSerializer.SerializeAsync(stream, Sample, cancellationToken: cancellationToken);
        stream.Position = 0;

        await SnapBinary(stream).WithCancellation(cancellationToken);
    }
}
