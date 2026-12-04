using MessagePack;

namespace SnapIt.TUnit.IntegrationTests;

[MessagePackObject]
public record Shipment([property: Key(0)] int Id, [property: Key(1)] string Customer, [property: Key(2)] double Weight);

/// <summary>A serializer SnapIt does not know, through custom writers: as text (design.md §5.4) and as bytes (§6.4).</summary>
public class MessagePackTests
{
    private static readonly Shipment Sample = new(1, "Ann", 12.5);

    /// <summary>One writer shared by several tests.</summary>
    private static readonly SnapWriter<Shipment> Json = (w, v) => w.Write(MessagePackSerializer.ConvertToJson(MessagePackSerializer.Serialize(v)));

    [Test]
    public Task WriterLambda() => Snap(Sample, (w, v) => w.Write(MessagePackSerializer.ConvertToJson(MessagePackSerializer.Serialize(v))));

    [Test]
    public Task SharedWriter() => Snap(Sample with { Id = 2 }, Json).Replace("Ann", "<customer>");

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
