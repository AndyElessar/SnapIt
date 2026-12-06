using System.Runtime.CompilerServices;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>
/// String-marker From/To has two implementations: in memory (synchronous sources, and asynchronous
/// sources read whole) and streamed (asynchronous sources otherwise). Both must give the same result,
/// message and received file (design.md §6.1).
/// </summary>
public class MarkerPathsTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private record Outcome(string? Error, string? Received);

    /// <summary>A marker step: <c>+x</c> is <c>From("x")</c>, <c>-x</c> is <c>To("x")</c>.</summary>
    private static bool IsFrom(string step) => step[0] == '+';

    private static WholeSnap Apply(WholeSnap snap, string[] steps)
    {
        foreach (string step in steps)
        {
            snap = IsFrom(step) ? snap.From(step[1..]) : snap.To(step[1..]);
        }

        return snap;
    }

    private static AsyncWholeSnap Apply(AsyncWholeSnap snap, string[] steps)
    {
        foreach (string step in steps)
        {
            snap = IsFrom(step) ? snap.From(step[1..]) : snap.To(step[1..]);
        }

        return snap;
    }

    /// <summary>Runs one path in its own directory; the directory is replaced with &lt;dir&gt; in the message.</summary>
    private async Task<Outcome> Run(string path, string? expected, Func<SnapshotTarget, Task> snap)
    {
        string dir = Path.Combine(_dir, path);
        Directory.CreateDirectory(dir);
        SnapshotTarget target = new(dir, "MyTest.Method");
        if (expected is not null)
        {
            File.WriteAllText(target.ExpectedPath, expected);
        }

        string? error = null;
        try
        {
            await snap(target);
        }
        catch (SnapItException ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message.Replace(dir, "<dir>")}";
        }

        string? received = File.Exists(target.ReceivedPath) ? File.ReadAllText(target.ReceivedPath) : null;
        return new(error, received);
    }

    [Test]
    [Arguments("head [START] body [END] tail", null, new[] { "+[START]", "-[END]" })]
    [Arguments("head [START] body [END] tail", "[START] body [END]", new[] { "+[START]", "-[END]" })]   // Match
    [Arguments("xaaab-y", null, new[] { "+aab" })]
    [Arguments("b1 a b2 c b3", null, new[] { "+a", "+b", "-c" })]
    [Arguments("aXa", null, new[] { "+a", "-a" })]                       // To finds the From marker itself
    [Arguments("a b c d", null, new[] { "-c", "+b" })]
    [Arguments("a\r\nb\r\nc", null, new[] { "+\r\nb", "-c" })]           // Markers see \r\n before normalization
    [Arguments("a\r\nb\r\nc", "\nb\nc", new[] { "+\r\nb" })]
    [Arguments("a b c", null, new[] { "+a", "-missing" })]                // Missing marker
    [Arguments("a b c", null, new[] { "-b", "+c" })]                      // From searches only what To kept
    [Arguments("abc", null, new[] { "+abcd" })]                           // Marker longer than the content
    [Arguments("a b c d", null, new[] { "-c", "-b" })]                    // The second To ends first; the first still needs "c"
    [Arguments("x a b c d", null, new[] { "+a", "-c", "-b" })]
    [Arguments("a b d", null, new[] { "-c", "-b" })]                      // The first To is missing, after the second was found
    public async Task AllPaths_GiveTheSameResult(string content, string? expected, string[] steps)
    {
        Outcome inMemory = await Run("sync", expected, t => Apply(SnapFactory.Create(content, t), steps));

        // FromIndex(_ => 0) keeps everything but makes the asynchronous source be read whole
        Outcome readWhole = await Run("whole", expected, t => Apply(SnapFactory.Create(Produce(content, 2), t).FromIndex(_ => 0), steps));
        await Assert.That(readWhole).IsEqualTo(inMemory);

        foreach (int size in Enumerable.Range(1, 8))
        {
            Outcome streamed = await Run($"stream{size}", expected, t => Apply(SnapFactory.Create(Produce(content, size), t), steps));
            await Assert.That(streamed).IsEqualTo(inMemory);
        }
    }

    private static async IAsyncEnumerable<string> Produce(string text, int size, [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (char[] chunk in text.Chunk(size))
        {
            await Task.Yield();
            yield return new string(chunk);
        }
    }
}
