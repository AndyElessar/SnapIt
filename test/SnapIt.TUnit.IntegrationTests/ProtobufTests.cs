using Google.Protobuf;

namespace SnapIt.TUnit.IntegrationTests;

/// <summary>A second serializer SnapIt does not know (Parcel.proto), snapshotted as bytes (design.md §6.4).</summary>
public class ProtobufTests
{
    private static readonly Parcel Sample = new() { Id = 1, Customer = "Ann", Weight = 12.5 };

    [Test]
    public Task Binary() => SnapBinary(Sample, (w, v) => v.WriteTo(w));

    [Test]
    public Task BinaryBytes() => SnapBinary(Sample.ToByteArray());

    [Test]
    public async Task BinaryStream(CancellationToken cancellationToken)
    {
        MemoryStream stream = new();
        Sample.WriteTo(stream);
        stream.Position = 0;

        await SnapBinary(stream).WithCancellation(cancellationToken);
    }
}
