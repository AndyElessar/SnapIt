using System.Text;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>
/// The block-by-block comparison (design.md §8) must give the same result as comparing whole strings,
/// whatever the block size and however the content is cut.
/// </summary>
public class ExpectedComparerTests
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly string[] Texts =
    [
        "", "\n", "\r", "\r\n", "a", "a\n", "a\r\n", "a\r", "a\n\n", "a\r\n\r\n", "a\r\r", "ab",
        "a\nb", "a\r\nb", "a\rb", "a\n\nb", "a\r\rb", "a\r\n\nb", "a\nb\n", "a\r\nb\r\n",
        "\n\na", "\r\n\r\na", "\ra", "中文\r\n😀x", "中文\n😀y\n", "中文\r😀x\r",

        // Lone surrogates: each is U+FFFD in a file, so as expected text these are files with U+FFFD
        "a\uD83Db", "a\uDE00b", "a\uD83D", "a\uD83D\n", "a\uD83D\r\nb", "\uD83D\uD83D", "\uD83D\uD83D😀",
        "\uD83D\r\uDE00", "😀", "a😀b",
    ];

    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>
    /// The comparison of whole strings that the comparer replaces. The content is compared as a
    /// snapshot file holds it: a lone surrogate is U+FFFD (design.md §7.3).
    /// </summary>
    private static (bool Match, long Matched) Reference(string content, byte[] expectedBytes)
    {
        using StreamReader reader = new(new MemoryStream(expectedBytes), Utf8NoBom, detectEncodingFromByteOrderMarks: true);
        string actual = Prepare(Utf8NoBom.GetString(Utf8NoBom.GetBytes(content)));
        string expected = Prepare(reader.ReadToEnd());
        return (actual == expected, actual.AsSpan().CommonPrefixLength(expected));

        static string Prepare(string text)
        {
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            return normalized.EndsWith('\n') ? normalized[..^1] : normalized;
        }
    }

    /// <summary>Compares with the content cut in two at <paramref name="cut"/>.</summary>
    private static (bool Match, long Matched) Compare(string path, int bufferSize, string content, int cut)
    {
        using ExpectedComparer comparer = ExpectedComparer.Open(path, bufferSize)!;
        comparer.Append(content.AsSpan(0, cut));
        comparer.Append(content.AsSpan(cut));
        bool match = comparer.Complete();
        return (match, comparer.Matched);
    }

    /// <summary>Every block size and every cut of the content, against the reference.</summary>
    private static List<string> Differences(string path, byte[] expectedBytes, string content, IEnumerable<int> bufferSizes)
    {
        List<string> differences = [];
        (bool Match, long Matched) reference = Reference(content, expectedBytes);
        foreach (int bufferSize in bufferSizes)
        {
            for (int cut = 0; cut <= content.Length; cut++)
            {
                (bool Match, long Matched) result = Compare(path, bufferSize, content, cut);
                if (result != reference)
                {
                    differences.Add($"{Path.GetFileName(path)}, content {Escape(content)}, buffer {bufferSize}, cut {cut}: {result}, reference {reference}");
                }
            }
        }

        return differences;

        static string Escape(string text) =>
            string.Concat(text.Select(c => c switch
            {
                '\r' => "\\r",
                '\n' => "\\n",
                _ when char.IsSurrogate(c) => $"\\u{(int)c:X4}",
                _ => c.ToString(),
            }));
    }

    [Test]
    public async Task EveryPairOfTexts_GivesTheSameResultAsWholeStrings()
    {
        List<string> differences = [];
        for (int e = 0; e < Texts.Length; e++)
        {
            byte[] expectedBytes = Utf8NoBom.GetBytes(Texts[e]);
            string path = Write($"expected{e}.txt", expectedBytes);
            foreach (string content in Texts)
            {
                differences.AddRange(Differences(path, expectedBytes, content, [4, 5, 7, 64]));
            }
        }

        await Assert.That(differences).IsEmpty();
    }

    public static IEnumerable<Func<Encoding>> EncodingsWithByteOrderMark() =>
    [
        () => new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
        () => new UnicodeEncoding(bigEndian: false, byteOrderMark: true),
        () => new UnicodeEncoding(bigEndian: true, byteOrderMark: true),
        () => new UTF32Encoding(bigEndian: false, byteOrderMark: true),
        () => new UTF32Encoding(bigEndian: true, byteOrderMark: true),
    ];

    [Test]
    [MethodDataSource(nameof(EncodingsWithByteOrderMark))]
    public async Task ByteOrderMark_SelectsTheEncoding(Encoding encoding)
    {
        const string Text = "中文\r\n😀x\n";
        byte[] expectedBytes = [.. encoding.Preamble, .. encoding.GetBytes(Text)];
        string path = Write("expected.txt", expectedBytes);

        List<string> differences = [];
        foreach (string content in (string[])[Text, "中文\n😀x", "中文\n😀y", "中文"])
        {
            differences.AddRange(Differences(path, expectedBytes, content, [4, 5, 7, 64]));
        }

        await Assert.That(differences).IsEmpty();
        await Assert.That(Compare(path, 64, "中文\n😀x", cut: 0).Match).IsTrue();
    }

    [Test]
    public async Task InvalidUtf8_BecomesTheReplacementCharacter()
    {
        byte[] expectedBytes = [(byte)'a', 0xFF, (byte)'b', 0xE4, 0xB8];   // A stray byte, and a character cut off at the end
        string path = Write("expected.txt", expectedBytes);

        List<string> differences = Differences(path, expectedBytes, "a\uFFFDb\uFFFD", [4, 5, 64]);

        await Assert.That(differences).IsEmpty();
        await Assert.That(Compare(path, 64, "a\uFFFDb\uFFFD", cut: 0).Match).IsTrue();
    }

    [Test]
    public async Task ContentLargerThanTheBlocks_Matches_WithTheDefaultBlockSize()
    {
        StringBuilder sb = new();
        for (int i = 0; sb.Length < 200_000; i++)
        {
            sb.Append($"line {i}: 中文 😀\r\n");
        }

        string content = sb.ToString();
        string path = Write("expected.txt", Utf8NoBom.GetBytes(content.Replace("\r\n", "\n")));

        using ExpectedComparer comparer = ExpectedComparer.Open(path)!;
        comparer.Append(content);

        await Assert.That(comparer.Complete()).IsTrue();
    }

    [Test]
    public async Task ContentLargerThanTheBlocks_ReportsWhereItDiffers()
    {
        string expected = new('x', 100_000);
        string content = string.Concat(expected.AsSpan(0, 70_000), "y", expected.AsSpan(70_001));
        string path = Write("expected.txt", Utf8NoBom.GetBytes(expected));

        using ExpectedComparer comparer = ExpectedComparer.Open(path)!;
        comparer.Append(content);

        await Assert.That(comparer.Complete()).IsFalse();
        await Assert.That(comparer.Matched).IsEqualTo(70_000);
    }

    [Test]
    public async Task MissingFile_OrMissingDirectory_IsNull()
    {
        await Assert.That(ExpectedComparer.Open(Path.Combine(_dir, "missing.txt"))).IsNull();
        await Assert.That(ExpectedComparer.Open(Path.Combine(_dir, "missing", "x.txt"))).IsNull();
    }
}
