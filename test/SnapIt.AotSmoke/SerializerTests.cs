using Google.Protobuf;
using MessagePack;

namespace SnapIt.AotSmoke;

[MessagePackObject]
public record Shipment([property: Key(0)] int Id, [property: Key(1)] string Customer, [property: Key(2)] double Weight);

/// <summary>Third-party binary serializers under NativeAOT, through binary writers (design.md §6.4).</summary>
public class SerializerTests
{
    // DefaultAot: only source-generated formatters; the default options are reported as AOT-unsafe (IL2026/IL3050)
    [Test]
    public Task MessagePackWriter() =>
        SnapBinary(new Shipment(1, "Ann", 12.5), (w, v) => MessagePackSerializer.Serialize(w, v, MessagePackSerializerOptions.DefaultAot));

    [Test]
    public Task ProtobufWriter() =>
        SnapBinary(new Parcel { Id = 1, Customer = "Ann", Weight = 12.5 }, (w, v) => v.WriteTo(w));
}
