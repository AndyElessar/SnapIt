using System.Text;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary><c>WithExtension</c> replaces the extension of the snapshot files (design.md §7.1).</summary>
public class ExtensionTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private string[] Files => [.. Directory.GetFiles(_dir).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal)];

    private static async IAsyncEnumerable<string> Async(params string[] items)
    {
        foreach (string item in items)
        {
            await Task.Yield();
            yield return item;
        }
    }

    [Test]
    public async Task EveryBuilder_WritesTheReceivedFileWithTheExtension()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.Create("<a/>", Target).WithCaseName("whole").WithExtension("xml"));
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.Create("a\nb", Target).WithCaseName("line").Split().WithExtension("log"));
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.Create(Async("<a/>"), Target).WithCaseName("async-whole").WithExtension("xml"));
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.Create(Async("a\nb"), Target).WithCaseName("async-line").Split().WithExtension("log"));
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.CreateBinary([1, 0, 2], Target).WithCaseName("binary").WithExtension("msgpack"));
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.CreateBinary(new MemoryStream([1, 0, 2]), Target).WithCaseName("async-binary").WithExtension("msgpack"));

        await Assert.That(Files).IsEquivalentTo(
        [
            "MyTest.Method@async-binary.received.msgpack",
            "MyTest.Method@async-line.received.log",
            "MyTest.Method@async-whole.received.xml",
            "MyTest.Method@binary.received.msgpack",
            "MyTest.Method@line.received.log",
            "MyTest.Method@whole.received.xml",
        ]);
    }

    [Test]
    public async Task MatchingExpectedFile_Passes_AndDeletesAnOlderReceivedFile()
    {
        File.WriteAllText(Path.Combine(_dir, "MyTest.Method.expected.xml"), "<a/>\r\n");
        File.WriteAllText(Path.Combine(_dir, "MyTest.Method.received.xml"), "old");

        await SnapFactory.Create("<a/>", Target).WithExtension("xml");

        await Assert.That(Files).IsEquivalentTo(["MyTest.Method.expected.xml"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Mismatch_NamesTheFilesWithTheExtension_AndShowsTheDiff()
    {
        File.WriteAllText(Path.Combine(_dir, "MyTest.Method.expected.xml"), "<a/>");

        SnapshotMismatchException? error = await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.Create("<b/>", Target).WithExtension("xml"));

        await Assert.That(error!.ExpectedPath).IsEqualTo(Path.Combine(_dir, "MyTest.Method.expected.xml"));
        await Assert.That(error.ReceivedPath).IsEqualTo(Path.Combine(_dir, "MyTest.Method.received.xml"));
        await Assert.That(error.Message).Contains("-<a/>");
        await Assert.That(error.Message).Contains("+<b/>");
    }

    [Test]
    public async Task Json_KeepsItsFormatting_UnderAnotherExtension()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.CreateJson("""{"a":1}""", SnapJsonOptions.None, Target).WithExtension("jsonc"));

        await Assert.That(File.ReadAllText(Path.Combine(_dir, "MyTest.Method.received.jsonc"))).IsEqualTo("{\n  \"a\": 1\n}");
    }

    [Test]
    public async Task TheEntryPointStillDecidesHowTheContentIsCompared()
    {
        // Text under .bin: line endings are normalized. Bytes under .txt: they are not.
        File.WriteAllText(Path.Combine(_dir, "MyTest.Method@text.expected.bin"), "a\r\nb\r\n");
        File.WriteAllBytes(Path.Combine(_dir, "MyTest.Method@bytes.expected.txt"), "a\r\nb"u8.ToArray());

        await SnapFactory.Create("a\nb", Target).WithCaseName("text").WithExtension("bin");
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.CreateBinary("a\nb"u8, Target).WithCaseName("bytes").WithExtension("txt"));
    }

    [Test]
    public async Task ALeadingDotIsDropped_AndTheLastCallWins()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(
            () => SnapFactory.Create("x", Target).WithExtension("xml").WithExtension(".Html"));

        await Assert.That(Files).IsEquivalentTo(["MyTest.Method.received.Html"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("")]
    [Arguments(".")]
    [Arguments("..xml")]
    [Arguments("tar.gz")]
    [Arguments("x ml")]
    [Arguments("a/b")]
    [Arguments("a_b")]
    [Arguments("é")]
    public async Task AnExtensionThatIsNotLettersAndDigits_ThrowsAtOnce(string extension)
    {
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).WithExtension(extension); }).Throws<ArgumentException>();
        await Assert.That(() => { _ = SnapFactory.CreateBinary([1], Target).WithExtension(extension); }).Throws<ArgumentException>();
    }

    [Test]
    public async Task ANullExtension_ThrowsAtOnce()
    {
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).WithExtension(null!); }).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task TheSameName_WithDifferentExtensions_Fails()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create("x", Target).WithExtension("xml"));

        SnapshotConfigurationException? error = await Assert.ThrowsAsync<SnapshotConfigurationException>(
            () => SnapFactory.Create("x", Target).WithExtension("html"));

        await Assert.That(error!.Message).Contains("'.xml' and '.html'");
    }

    [Test]
    public async Task TheSameName_AndTheSameExtension_RunsAgain()
    {
        File.WriteAllText(Path.Combine(_dir, "MyTest.Method.expected.xml"), "x");

        await SnapFactory.Create("x", Target).WithExtension("xml");
        await SnapFactory.Create("x", Target).WithExtension(".xml");
    }

    [Test]
    public async Task Accepting_WritesTheExpectedFileWithTheExtension()
    {
        SnapshotAcceptance.Override((Requested: true, OnCi: false));   // For this test only: it follows the async flow

        await (Task)SnapFactory.CreateBinary(Encoding.UTF8.GetBytes("x"), Target).WithExtension("msgpack");

        await Assert.That(Files).IsEquivalentTo(["MyTest.Method.expected.msgpack"], CollectionOrdering.Matching);
    }
}
