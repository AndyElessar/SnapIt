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
    private async Task<Outcome> Run(string path, byte[]? expected, Func<SnapshotTarget, Task> snap)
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
            await snap(target);
        }
        catch (SnapshotMismatchException ex)
        {
            error = ex.Message.Replace(dir, "<dir>");
        }

        string? received = File.Exists(target.ReceivedPath) ? File.ReadAllText(target.ReceivedPath) : null;
        return new(error, received);
    }

    private Task<Outcome> RunInMemory(string path, string content, byte[]? expected) =>
        Run(path, expected, target => SnapFactory.Create(content, target));

    private async Task AssertSameOutcome(string content, byte[]? expected)
    {
        Outcome inMemory = await RunInMemory("sync", content, expected);
        Outcome streamed = await Run("async", expected, target => SnapFactory.Create(new StringReader(content), target));

        await Assert.That(inMemory).IsEqualTo(streamed);
    }

    /// <summary>Each part is one chunk of the streamed path.</summary>
    private static async IAsyncEnumerable<string> Chunks(IEnumerable<string> parts)
    {
        foreach (string part in parts)
        {
            await Task.Yield();
            yield return part;
        }
    }

    private static readonly string[] Texts =
    [
        "", "\n", "\r\n", "a", "a\n", "a\r\n", "a\r", "a\n\n", "ab", "a\nb", "a\r\nb", "a\rb", "a\n\nb", "a\r\nb\r\n", "中文\r\n😀x",

        // Lone surrogates: each is U+FFFD in a file (design.md §7.3). As expected text, "\uD83D\uD83D"
        // is a file with two U+FFFD, where the content "😀" must not match however it is cut
        "a\uD83Db", "a\uDE00b", "a\uD83D", "a\uD83D\nb", "\uD83D\uD83D", "😀",
    ];

    /// <summary>
    /// The streamed path starts the received file at the first difference, from the expected file
    /// (design.md §8). Wherever the content is cut, the result must be that of the in-memory path.
    /// </summary>
    [Test]
    public async Task StreamedInTwoChunks_GivesTheSameResult_WhereverTheContentIsCut()
    {
        List<string> differences = [];
        for (int e = 0; e < Texts.Length; e++)
        {
            byte[] expected = Encoding.UTF8.GetBytes(Texts[e]);
            for (int c = 0; c < Texts.Length; c++)
            {
                string content = Texts[c];
                Outcome inMemory = await RunInMemory($"{e}-{c}-sync", content, expected);
                for (int cut = 0; cut <= content.Length; cut++)
                {
                    string[] parts = [content[..cut], content[cut..]];
                    Outcome streamed = await Run($"{e}-{c}-async", expected, target => SnapFactory.Create(Chunks(parts), target));
                    if (streamed != inMemory)
                    {
                        differences.Add($"expected {e}, content {c}, cut {cut}: {streamed}, in memory {inMemory}");
                    }
                }
            }
        }

        await Assert.That(differences).IsEmpty();
    }

    /// <summary>
    /// Line mode pushes its lines through the streamed comparison (design.md §8). Every line ends
    /// with \n (design.md §6.2), so <c>Split()</c> alone gives the result of whole mode, also when
    /// the content ends with an empty line.
    /// </summary>
    [Test]
    public async Task LineMode_GivesTheSameResultAsWholeMode()
    {
        List<string> differences = [];
        for (int e = 0; e < Texts.Length; e++)
        {
            byte[] expected = Encoding.UTF8.GetBytes(Texts[e]);
            for (int c = 0; c < Texts.Length; c++)
            {
                string content = Texts[c];
                Outcome whole = await RunInMemory($"{e}-{c}-whole", content, expected);
                Outcome lines = await Run($"{e}-{c}-lines", expected, target => SnapFactory.Create(content, target).Split());

                // The received file differs only in its end: line mode ends every line with \n
                string normalized = Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(content)).Replace("\r\n", "\n").Replace('\r', '\n');
                string received =normalized.Length == 0 || normalized.EndsWith('\n') ? normalized : normalized + "\n";
                Outcome wanted = whole with { Received = whole.Received is null ? null : received };
                if (lines != wanted)
                {
                    differences.Add($"expected {e}, content {c}: {lines}, whole mode {wanted}");
                }
            }
        }

        await Assert.That(differences).IsEmpty();
    }

    [Test]
    [Arguments(0)]          // The first char differs: nothing matched
    [Arguments(50_000)]     // In the second block of the expected file
    [Arguments(149_999)]    // The last char
    [Arguments(-1)]         // The content is the start of the expected file
    [Arguments(-2)]         // The expected file is the start of the content
    public async Task StreamedLargeContent_GivesTheSameResult_WhenItDiffers(int position)
    {
        // CRLF and chars of several bytes: chars, normalized chars and bytes all count differently
        StringBuilder sb = new();
        for (int i = 0; sb.Length < 150_000; i++)
        {
            sb.Append($"line {i}: 中文 😀\r\n");
        }

        string text = sb.ToString(0, 150_000);
        byte[] expected = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text)];
        string content = position switch
        {
            -1 => text[..100_000],
            -2 => text + "more\n",
            _ => string.Concat(text.AsSpan(0, position), "#", text.AsSpan(position + 1)),
        };

        Outcome inMemory = await RunInMemory("sync", content, expected);
        Outcome streamed = await Run(
            "async", expected, target => SnapFactory.Create(Chunks(content.Chunk(7001).Select(chunk => new string(chunk))), target));

        await Assert.That(inMemory.Error).IsNotNull();
        await Assert.That(streamed).IsEqualTo(inMemory);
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
