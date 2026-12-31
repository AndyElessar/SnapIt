using System.Text.RegularExpressions;

namespace SnapIt.TUnit.IntegrationTests;

public partial class ReplaceTests
{
    private const string Log = """
        10:15:02 order 3f2504e0-4f89-11d3-9a0c-0305e82c3301 created
        10:15:03 order 3f2504e0-4f89-11d3-9a0c-0305e82c3301 shipped
        """;

    [GeneratedRegex(@"\d{2}:\d{2}:\d{2}")]
    private static partial Regex Time { get; }

    [GeneratedRegex(@"\b[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\b")]
    private static partial Regex Guid { get; }

    [Test]
    public Task WholeMode() => Snap(Log).Replace(Time, "<time>").Replace(Guid, "<id>");

    [Test]
    public Task LineMode() => Snap(Log).Split().Replace(Time, "<time>").Exclude(l => l.EndsWith("shipped"));

    [Test]
    public Task AsyncSource() => Snap(new StringReader(Log)).Replace(Guid, "<id>").Replace("order", "Order");

    // Shared scrubbers and numbered GUIDs (design.md §6.3)

    private const string TwoOrders = """
        10:15:02 order 3f2504e0-4f89-11d3-9a0c-0305e82c3301 created
        10:15:03 order 9b2e1c7a-0000-4000-8000-0305e82c3302 created

        10:15:04 order 3F2504E0-4F89-11D3-9A0C-0305E82C3301 shipped
        """;

    [GeneratedRegex(@"\b(created|shipped)\b")]
    private static partial Regex Status { get; }

    private static readonly Replacement[] Scrub = [Replacement.Guids, new(Time, "<time>"), new(Status, m => m.Value.ToUpperInvariant())];

    [Test]
    public Task SharedReplacements() => Snap(TwoOrders).Replace(Scrub);

    [Test]
    public Task SharedReplacementsInAsyncLines() =>
        Snap(new StringReader(TwoOrders)).Split().Exclude(Line.IsBlank).Replace(Scrub).Exclude(Line.EndsWith("Guid_2 CREATED"));

    [Test]
    public Task ScrubGuids() => Snap(TwoOrders).ScrubGuids().Split().From(Line.Contains("Guid_2"));

    // The values change on every run; the snapshot keeps which of them are the same instant
    [Test]
    public Task ScrubDateTimes()
    {
        DateTimeOffset created = DateTimeOffset.Now;
        return Snap($"created {created:O}\nshipped {created.AddDays(1):O}\nseen {created:O}\nutc {created.UtcDateTime:O}").ScrubDateTimes();
    }
}
