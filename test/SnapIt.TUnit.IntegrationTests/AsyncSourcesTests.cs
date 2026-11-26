using System.Text;

namespace SnapIt.TUnit.IntegrationTests;

/// <summary>Asynchronous sources, end to end through the generator.</summary>
public class AsyncSourcesTests
{
    private static async IAsyncEnumerable<string> StreamTokens()
    {
        foreach (string token in new[] { "Async ", "tokens ", "arrive ", "one by one" })
        {
            await Task.Yield();
            yield return token;
        }
    }

    [Test]
    public Task AsyncEnumerable() => Snap(StreamTokens());

    [Test]
    public Task AsyncLines() => SnapLines(StreamTokens()).Exclude(l => l.StartsWith("arrive"));

    [Test]
    public Task StreamWithLineFilters() =>
        Snap(new MemoryStream(Encoding.UTF8.GetBytes("header\r\nkeep 1\r\nnoise\r\nkeep 2\r\nfooter")))
            .Split()
            .Exclude(l => l.StartsWith("noise"))
            .From(l => l.StartsWith("keep"))
            .To(l => l.SequenceEqual("keep 2"));

    [Test]
    public Task ChunkModeWithMarkers() =>
        Snap(new MemoryStream(Encoding.UTF8.GetBytes("""{"total":2,"items":[{"id":1},{"id":2}],"next":null}""")))
            .Buffer(8)
            .From("\"items\"")
            .To("]");

    [Test]
    public async Task TextReaderAwaited(CancellationToken cancellationToken)
    {
        using StringReader reader = new("awaited with a cancellation token");

        await Snap(reader).WithCancellation(cancellationToken);
    }
}
