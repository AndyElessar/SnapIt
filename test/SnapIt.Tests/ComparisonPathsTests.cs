using System.Text;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>
/// Synchronous sources compare in memory, asynchronous sources stream through the session
/// (design.md §8). Both paths must give the same result, message and received file.
/// </summary>
public class ComparisonPathsTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private record Outcome(string? Error, string? Received);

    /// <summary>Runs one path in its own directory; the directory is replaced with &lt;dir&gt; in the message.</summary>
    private async Task<Outcome> Run(string path, string content, byte[]? expected, bool streamed)
    {
        string dir = Path.Combine(_dir, path);
        Directory.CreateDirectory(dir);
        SnapshotTarget target = new(dir, "MyTest.Method");
        if (expected is not null)
        {
            File.WriteAllBytes(target.ExpectedPath, expected);
        }

        string? error = null;
        try
        {
            Task snap = streamed ? SnapFactory.Create(new StringReader(content), target) : SnapFactory.Create(content, target);
            await snap;
        }
        catch (SnapshotMismatchException ex)
        {
            error = ex.Message.Replace(dir, "<dir>");
        }

        string? received = File.Exists(target.ReceivedPath) ? File.ReadAllText(target.ReceivedPath) : null;
        return new(error, received);
    }

    private async Task AssertSameOutcome(string content, byte[]? expected)
    {
        Outcome inMemory = await Run("sync", content, expected, streamed: false);
        Outcome streamed = await Run("async", content, expected, streamed: true);

        await Assert.That(inMemory).IsEqualTo(streamed);
    }

    [Test]
    [Arguments("a\nb", "a\nb")]                  // Match
    [Arguments("a\r\nb\r\n", "a\nb")]            // Line endings and final newline are ignored
    [Arguments("a\rb", "a\nb")]
    [Arguments("a\nb\n", "a\r\nb")]
    [Arguments("a\nb", "a\nb\n")]
    [Arguments("x\r", "x")]                      // A final \r is a final newline
    [Arguments("", "")]
    [Arguments("\n", "")]
    [Arguments("", "\r\n")]
    [Arguments("abc\ndef", "abc\ndxf")]          // Mismatch at line 2, column 2
    [Arguments("abc\r\ndef", "abc\r\nxef")]      // Same, with CRLF on both sides
    [Arguments("a", "ab")]                       // Content shorter
    [Arguments("ab", "a")]                       // Content longer
    [Arguments("a\n\n", "a\n")]                  // Only one final newline is ignored
    [Arguments("a\n", "a\nb")]
    [Arguments("a\nb", "a\n\nb")]
    public async Task BothPaths_GiveTheSameResult(string content, string expected) =>
        await AssertSameOutcome(content, Encoding.UTF8.GetBytes(expected));

    [Test]
    [Arguments("a\r\nb")]
    [Arguments("")]
    public async Task BothPaths_WithoutExpectedFile_WriteTheSameReceivedFile(string content) =>
        await AssertSameOutcome(content, expected: null);

    [Test]
    public async Task BothPaths_IgnoreBomInExpectedFile() =>
        await AssertSameOutcome("中文", [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("中文\n")]);

    [Test]
    public async Task BothPaths_ReportTheSameMismatch_AfterABomInExpectedFile() =>
        await AssertSameOutcome("中x", [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("中文")]);
}
