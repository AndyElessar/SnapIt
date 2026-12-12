namespace SnapIt.Tool.Tests;

public class AppTests
{
    private readonly string _directory = Directory.CreateTempSubdirectory("snapit-tool-").FullName;

    [After(Test)]
    public void DeleteDirectory() => Directory.Delete(_directory, recursive: true);

    /// <summary>Full path of a file under the test directory.</summary>
    private string At(params string[] parts) => Path.Combine([_directory, .. parts]);

    private string Write(string content, params string[] parts)
    {
        string path = At(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string WriteBytes(byte[] content, string name)
    {
        string path = At(name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private (int ExitCode, string Output, string Error) Run(bool color, params string[] args)
    {
        StringWriter output = new() { NewLine = "\n" };
        StringWriter error = new() { NewLine = "\n" };
        int exitCode = App.Run(args, output, error, color, _directory);
        return (exitCode, output.ToString(), error.ToString());
    }

    private (int ExitCode, string Output, string Error) Run(params string[] args) => Run(color: false, args);

    // ----- Arguments -----

    [Test]
    public async Task NoCommand_IsAUsageError()
    {
        (int exitCode, string output, string error) = Run();

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(output).IsEmpty();
        await Assert.That(error).StartsWith("snapit: A command is required.\n");
        await Assert.That(error).Contains("Usage:");
    }

    [Test]
    [Arguments("--help")]
    [Arguments("-h")]
    public async Task Help_PrintsTheUsage(string option)
    {
        (int exitCode, string output, string error) = Run(option);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).Contains("snapit diff [--filter <pattern>] [path...]");
        await Assert.That(output).Contains("snapit accept [--filter <pattern>] [path...]");
        await Assert.That(output).Contains("snapit orphans [--delete] [--strict] [path...]");
        await Assert.That(error).IsEmpty();
    }

    [Test]
    public async Task Help_AnywhereOnTheCommandLine_PrintsTheUsage_AndRunsNoCommand()
    {
        Write("1", "A.received.txt");

        (int exitCode, string output, string error) = Run("accept", "--filter", "A", "--help");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).StartsWith("Usage:");
        await Assert.That(error).IsEmpty();
        await Assert.That(File.Exists(At("A.received.txt"))).IsTrue();
    }

    [Test]
    public async Task UnknownCommand_IsAUsageError()
    {
        (int exitCode, _, string error) = Run("show");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error).StartsWith("snapit: Unknown command 'show'.\n");
    }

    [Test]
    public async Task UnknownOption_IsAUsageError()
    {
        (int exitCode, _, string error) = Run("diff", "--json");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error).StartsWith("snapit: Unknown option '--json'.\n");
    }

    [Test]
    public async Task FilterWithoutPattern_IsAUsageError()
    {
        (int exitCode, _, string error) = Run("diff", "--filter");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error).StartsWith("snapit: --filter needs a pattern.\n");
    }

    [Test]
    public async Task FilterTwice_IsAUsageError()
    {
        (int exitCode, _, string error) = Run("diff", "--filter", "A*", "--filter", "B*");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error).StartsWith("snapit: --filter can only be given once.\n");
    }

    [Test]
    public async Task PathThatIsNoDirectoryAndNoSnapshotFile_IsAUsageError()
    {
        Write("notes", "notes.md");

        (int exitCode, _, string error) = Run("diff", "notes.md");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error).StartsWith($"snapit: '{At("notes.md")}' is not a directory or a snapshot file");
    }

    [Test]
    [Arguments(false, null, true)]
    [Arguments(false, "", true)]
    [Arguments(false, "1", false)]
    [Arguments(true, null, false)]
    public async Task UseColor_OnlyOnATerminalWithoutNoColor(bool redirected, string? noColor, bool expected)
    {
        await Assert.That(App.UseColor(redirected, noColor)).IsEqualTo(expected);
    }

    // ----- diff: text -----

    [Test]
    public async Task Diff_NoReceivedFiles_SaysSo()
    {
        Write("a", "Test.expected.txt");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No received files found.\n");
    }

    [Test]
    public async Task Diff_ChangedLine_ShowsAUnifiedDiff()
    {
        Write("a\nb\nc\n", "Test.expected.txt");
        Write("a\nx\nc\n", "Test.received.txt");

        (int exitCode, string output, string error) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(error).IsEmpty();
        await Assert.That(output).IsEqualTo(
            $"""
            --- expected: {At("Test.expected.txt")}
            +++ received: {At("Test.received.txt")}
            @@ -1,3 +1,3 @@
             a
            -b
            +x
             c

            """);
    }

    [Test]
    public async Task Diff_NoExpectedFile_IsANewSnapshot()
    {
        Write("a\nb", "Test.received.txt");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"""
            --- expected: {At("Test.expected.txt")} (new snapshot)
            +++ received: {At("Test.received.txt")}
            @@ -0,0 +1,2 @@
            +a
            +b

            """);
    }

    [Test]
    public async Task Diff_EmptyNewSnapshot_IsStillADifference()
    {
        Write("", "Test.received.txt");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"""
            --- expected: {At("Test.expected.txt")} (new snapshot)
            +++ received: {At("Test.received.txt")}

            """);
    }

    [Test]
    public async Task Diff_SameContent_IsIdentical()
    {
        Write("a\r\nb\r\n", "Test.expected.txt");   // Newline style and the final newline do not count
        Write("a\nb", "Test.received.txt");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo(
            $"""
            --- expected: {At("Test.expected.txt")}
            +++ received: {At("Test.received.txt")}
            identical

            """);
    }

    [Test]
    public async Task Diff_Directory_IsSearchedRecursivelyInPathOrder_SkippingBinAndObj()
    {
        Write("1", "b", "B.received.txt");
        Write("1", "a", "deep", "A.received.txt");
        Write("1", "bin", "Skipped.received.txt");
        Write("1", "a", "obj", "Skipped.received.txt");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"""
            --- expected: {At("a", "deep", "A.expected.txt")} (new snapshot)
            +++ received: {At("a", "deep", "A.received.txt")}
            @@ -0,0 +1,1 @@
            +1

            --- expected: {At("b", "B.expected.txt")} (new snapshot)
            +++ received: {At("b", "B.received.txt")}
            @@ -0,0 +1,1 @@
            +1

            """);
    }

    [Test]
    public async Task Diff_OneIdenticalAndOneDifferent_ExitsWithOne()
    {
        Write("1", "A.expected.txt");
        Write("1", "A.received.txt");
        Write("1", "B.expected.txt");
        Write("2", "B.received.txt");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).Contains("identical\n\n--- expected: " + At("B.expected.txt"));
    }

    [Test]
    [Arguments("Test.received.txt")]
    [Arguments("Test.expected.txt")]
    public async Task Diff_SingleFile_ReceivedOrExpected_ShowsOnlyThatSnapshot(string name)
    {
        Write("1", "Test.expected.txt");
        Write("2", "Test.received.txt");
        Write("2", "Other.received.txt");

        (int exitCode, string output, _) = Run("diff", Path.Combine(".", name));   // Relative to the current directory

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"""
            --- expected: {At("Test.expected.txt")}
            +++ received: {At("Test.received.txt")}
            @@ -1,1 +1,1 @@
            -1
            +2

            """);
    }

    [Test]
    public async Task Diff_SubdirectoryPath_SearchesOnlyThere()
    {
        Write("1", "a", "A.received.txt");
        Write("1", "b", "B.received.txt");

        (_, string output, _) = Run("diff", "b");

        await Assert.That(output).StartsWith("--- expected: " + At("b", "B.expected.txt"));
        await Assert.That(output).DoesNotContain("A.received.txt");
    }

    [Test]
    [Arguments("Test.received.txt")]
    [Arguments("Test.expected.txt")]
    [Arguments("Missing.received.bin")]
    public async Task Diff_SingleFile_WithoutReceivedFile_HasNothingToShow(string name)
    {
        Write("1", "Test.expected.txt");

        (int exitCode, string output, _) = Run("diff", name);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No received files found.\n");
    }

    [Test]
    public async Task Diff_WithColor_StylesHeaderHunkAndChangedLines()
    {
        Write("a\nb", "Test.expected.txt");
        Write("a\nx", "Test.received.txt");

        (_, string output, _) = Run(color: true, "diff");

        await Assert.That(output).IsEqualTo(
            $"\e[1m--- expected: {At("Test.expected.txt")}\e[0m\n" +
            $"\e[1m+++ received: {At("Test.received.txt")}\e[0m\n" +
            "\e[36m@@ -1,2 +1,2 @@\e[0m\n" +
            " a\n" +
            "\e[31m-b\e[0m\n" +
            "\e[32m+x\e[0m\n");
    }

    // ----- Several paths and --filter -----

    /// <summary>The names of the snapshots that <c>accept</c> reports, in order.</summary>
    private string[] Accepted(params string[] args)
    {
        (int exitCode, string output, string error) = Run(["accept", .. args]);
        if (exitCode != 0)
        {
            throw new InvalidOperationException(error);
        }

        return [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.StartsWith("accepted: "))
            .Select(line => Path.GetFileName(line))];
    }

    [Test]
    public async Task SeveralPaths_GiveTheSnapshotsOfAll_InPathOrder()
    {
        Write("1", "b", "B.received.txt");
        Write("1", "a", "A.received.txt");
        Write("1", "c", "C.received.txt");

        await Assert.That(Accepted("b", Path.Combine("a", "A.received.txt")))
            .IsEquivalentTo(["A.expected.txt", "B.expected.txt"], CollectionOrdering.Matching);
        await Assert.That(File.Exists(At("c", "C.received.txt"))).IsTrue();
    }

    [Test]
    public async Task Snapshots_AreInOrdinalPathOrder_NotInTheOrderOfTheFileSystem()
    {
        // A file system lists "a" before "Z" or after it; ordinal order always has "Z" first
        Write("1", "a", "A.received.txt");
        Write("1", "Z.received.txt");

        await Assert.That(Accepted()).IsEquivalentTo(["Z.expected.txt", "A.expected.txt"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SeveralPaths_ThatReachTheSameSnapshot_HandleItOnce()
    {
        Write("1", "a", "A.received.txt");

        // The directory, the received file in other casing, and the expected file
        string[] accepted = Accepted("a", Path.Combine("A", "a.RECEIVED.txt"), Path.Combine("a", "A.expected.txt"));

        await Assert.That(accepted).IsEquivalentTo(["A.expected.txt"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("Order*", new[] { "OrderTests.Summary.expected.txt", "OrderTests.Discount@level=gold.expected.txt" })]   // In path order: "sub" comes last
    [Arguments("*.Summary", new[] { "OrderTests.Summary.expected.txt", "UserTests.Summary.expected.bin" })]
    [Arguments("ordertests.SUMMARY", new[] { "OrderTests.Summary.expected.txt" })]
    [Arguments("UserTests.Summar?", new[] { "UserTests.Summary.expected.bin" })]
    [Arguments("*@level=*", new[] { "OrderTests.Discount@level=gold.expected.txt" })]
    [Arguments("OrderTests", new string[0])]
    [Arguments("*.received.txt", new string[0])]
    public async Task Filter_KeepsSnapshotsWhoseWholeNameMatches_IgnoringCase(string pattern, string[] expected)
    {
        Write("1", "OrderTests.Summary.received.txt");
        Write("1", "sub", "OrderTests.Discount@level=gold.received.txt");
        WriteBytes([1], "UserTests.Summary.received.bin");

        await Assert.That(Accepted("--filter", pattern)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Filter_WorksBeforeAndAfterThePaths_AndOnASingleFile()
    {
        Write("1", "a", "A.received.txt");
        Write("1", "a", "B.received.txt");
        Write("1", "b", "A.received.txt");

        (int exitCode, string output, _) = Run("diff", "a", "--filter", "A");
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).StartsWith("--- expected: " + At("a", "A.expected.txt"));
        await Assert.That(output).DoesNotContain("B.received.txt");
        await Assert.That(output).DoesNotContain(At("b", "A.received.txt"));

        (_, string singleFile, _) = Run("diff", "--filter", "B", Path.Combine("a", "A.received.txt"));
        await Assert.That(singleFile).IsEqualTo("No received files found.\n");
    }

    [Test]
    public async Task Filter_ThatMatchesNothing_HasNothingToShow()
    {
        Write("1", "A.received.txt");

        (int exitCode, string output, _) = Run("diff", "--filter", "Z*");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No received files found.\n");
    }

    // ----- JSON snapshots (SnapJson): found, named, diffed and accepted as text -----

    [Test]
    public async Task Json_IsDiffedAsText_AndAccepted()
    {
        Write("{\n  \"a\": 1\n}", "Api.Order.expected.json");
        Write("{\n  \"a\": 2\n}", "Api.Order.received.json");

        (int exitCode, string output, _) = Run("diff", "--filter", "api.order");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $$"""
            --- expected: {{At("Api.Order.expected.json")}}
            +++ received: {{At("Api.Order.received.json")}}
            @@ -1,3 +1,3 @@
             {
            -  "a": 1
            +  "a": 2
             }

            """);

        await Assert.That(Accepted(At("Api.Order.expected.json"))).IsEquivalentTo(["Api.Order.expected.json"], CollectionOrdering.Matching);
        await Assert.That(File.ReadAllText(At("Api.Order.expected.json"))).IsEqualTo("{\n  \"a\": 2\n}");
    }

    // ----- Extensions from WithExtension (design.md §7.1, §11.1) -----

    [Test]
    public async Task CustomExtension_WithoutNulBytes_IsDiffedAsText_AndAccepted()
    {
        Write("<a/>\n<b/>", "Api.Order.expected.xml");
        Write("<a/>\n<c/>", "Api.Order.received.xml");

        (int exitCode, string output, _) = Run("diff", "--filter", "Api.Order");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $$"""
            --- expected: {{At("Api.Order.expected.xml")}}
            +++ received: {{At("Api.Order.received.xml")}}
            @@ -1,2 +1,2 @@
             <a/>
            -<b/>
            +<c/>

            """);

        await Assert.That(Accepted(At("Api.Order.expected.xml"))).IsEquivalentTo(["Api.Order.expected.xml"], CollectionOrdering.Matching);
        await Assert.That(File.ReadAllText(At("Api.Order.expected.xml"))).IsEqualTo("<a/>\n<c/>");
    }

    [Test]
    [Arguments(true, false)]    // A NUL byte in either file makes the snapshot binary
    [Arguments(false, true)]
    public async Task CustomExtension_WithANulByte_IsDiffedAsBinary(bool nulInExpected, bool nulInReceived)
    {
        WriteBytes(nulInExpected ? [1, 0, 2] : [1, 9, 2], "Wire.expected.msgpack");
        WriteBytes(nulInReceived ? [1, 0, 3] : [1, 9, 3], "Wire.received.msgpack");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).StartsWith(
            $"""
            --- expected: {At("Wire.expected.msgpack")} (3 bytes)
            +++ received: {At("Wire.received.msgpack")} (3 bytes)
            first difference at offset 0x
            """);
    }

    [Test]
    public async Task CustomExtension_NulByteAfterTheFirst8000Bytes_IsNotSeen()
    {
        byte[] content = [.. Enumerable.Repeat((byte)'a', 8000), 0];
        WriteBytes(content, "Big.received.dat");

        (_, string output, _) = Run("diff");

        // A text diff of a new snapshot: the content as one added line, and no length in the header
        await Assert.That(output).Contains("\n+aaaa");
        await Assert.That(output).DoesNotContain("bytes)");
    }

    [Test]
    public async Task FixedExtensions_DoNotLookAtTheContent()
    {
        WriteBytes([1, 0, 2], "Text.expected.txt");
        WriteBytes([1, 0, 3], "Text.received.txt");
        Write("a", "Bytes.expected.bin");
        Write("b", "Bytes.received.bin");

        (_, string output, _) = Run("diff");

        await Assert.That(output).Contains($"--- expected: {At("Bytes.expected.bin")} (1 bytes)");
        await Assert.That(output).Contains($"--- expected: {At("Text.expected.txt")}\n");
    }

    [Test]
    [Arguments("A.received.txt.bak")]      // Not at the end
    [Arguments("A.received")]              // No extension
    [Arguments("A.received.tar.gz")]       // The part before the extension is not .received
    [Arguments("A.received.x-y")]          // Not letters and digits
    [Arguments("received.txt")]            // No dot before it
    public async Task FilesThatOnlyLookLikeSnapshots_AreNotFound_AndAreAUsageErrorAsAPath(string name)
    {
        Write("1", name);

        (int directoryExitCode, string output, _) = Run("diff");
        (int fileExitCode, _, string error) = Run("diff", name);

        await Assert.That(directoryExitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No received files found.\n");
        await Assert.That(fileExitCode).IsEqualTo(2);
        await Assert.That(error).Contains("is not a directory or a snapshot file");
    }

    [Test]
    public async Task Filter_MatchesTheNameWithoutACustomExtension_AndANameWithReceivedInIt()
    {
        Write("1", "OrderTests.Summary.received.xml");
        Write("1", "Mail.received.Inbox.received.html");

        await Assert.That(Accepted("--filter", "OrderTests.Summary")).IsEquivalentTo(["OrderTests.Summary.expected.xml"], CollectionOrdering.Matching);
        await Assert.That(Accepted("--filter", "Mail.received.Inbox")).IsEquivalentTo(["Mail.received.Inbox.expected.html"], CollectionOrdering.Matching);
    }

    // ----- diff: binary -----

    private static byte[] Bytes(int count) => [.. Enumerable.Range(0, count).Select(value => (byte)value)];

    [Test]
    public async Task Diff_Binary_ShowsLengthsOffsetAndRowsAroundTheFirstDifference()
    {
        byte[] received = Bytes(0x58);
        received[0x32] = 0xFF;
        WriteBytes(Bytes(0x58), "Wire.expected.bin");
        WriteBytes(received, "Wire.received.bin");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"""
            --- expected: {At("Wire.expected.bin")} (88 bytes)
            +++ received: {At("Wire.received.bin")} (88 bytes)
            first difference at offset 0x32
            expected:
              00000020  20 21 22 23 24 25 26 27 28 29 2A 2B 2C 2D 2E 2F  | !"#$%&'()*+,-./|
              00000030  30 31 32 33 34 35 36 37 38 39 3A 3B 3C 3D 3E 3F  |0123456789:;<=>?|
              00000040  40 41 42 43 44 45 46 47 48 49 4A 4B 4C 4D 4E 4F  |@ABCDEFGHIJKLMNO|
            received:
              00000020  20 21 22 23 24 25 26 27 28 29 2A 2B 2C 2D 2E 2F  | !"#$%&'()*+,-./|
              00000030  30 31 FF 33 34 35 36 37 38 39 3A 3B 3C 3D 3E 3F  |01.3456789:;<=>?|
              00000040  40 41 42 43 44 45 46 47 48 49 4A 4B 4C 4D 4E 4F  |@ABCDEFGHIJKLMNO|

            """);
    }

    [Test]
    public async Task Diff_Binary_ShorterSide_EndsWithAPartialRow()
    {
        WriteBytes(Bytes(0x14), "Wire.expected.bin");
        WriteBytes(Bytes(0x12), "Wire.received.bin");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"""
            --- expected: {At("Wire.expected.bin")} (20 bytes)
            +++ received: {At("Wire.received.bin")} (18 bytes)
            first difference at offset 0x12
            expected:
              00000000  00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F  |................|
              00000010  10 11 12 13                                      |....|
            received:
              00000000  00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F  |................|
              00000010  10 11                                            |..|

            """);
    }

    [Test]
    public async Task Diff_Binary_EmptySide_ShowsEmpty()
    {
        WriteBytes([0x41], "Wire.expected.bin");
        WriteBytes([], "Wire.received.bin");

        (_, string output, _) = Run("diff");

        await Assert.That(output).IsEqualTo(
            $"""
            --- expected: {At("Wire.expected.bin")} (1 bytes)
            +++ received: {At("Wire.received.bin")} (0 bytes)
            first difference at offset 0x0
            expected:
              00000000  41                                               |A|
            received:
              (empty)

            """);
    }

    [Test]
    public async Task Diff_Binary_SameBytes_IsIdentical()
    {
        WriteBytes([1, 2, 3], "Wire.expected.bin");
        WriteBytes([1, 2, 3], "Wire.received.bin");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo(
            $"""
            --- expected: {At("Wire.expected.bin")} (3 bytes)
            +++ received: {At("Wire.received.bin")} (3 bytes)
            identical

            """);
    }

    [Test]
    public async Task Diff_Binary_NoExpectedFile_IsANewSnapshot()
    {
        WriteBytes([1, 2, 3], "Wire.received.bin");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEqualTo(
            $"""
            --- expected: {At("Wire.expected.bin")} (new snapshot)
            +++ received: {At("Wire.received.bin")} (3 bytes)

            """);
    }

    [Test]
    public async Task Diff_Binary_NewlineStyle_Counts()
    {
        WriteBytes("a\n"u8.ToArray(), "Wire.expected.bin");
        WriteBytes("a\r\n"u8.ToArray(), "Wire.received.bin");

        (int exitCode, string output, _) = Run("diff");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).Contains("first difference at offset 0x1\n");
    }

    // ----- accept -----

    [Test]
    public async Task Accept_RenamesReceivedToExpected_OverwritingIt()
    {
        Write("old", "A.expected.txt");
        Write("new", "A.received.txt");
        Write("first", "sub", "B.received.txt");
        WriteBytes([1, 2], "Wire.received.bin");

        (int exitCode, string output, string error) = Run("accept");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(error).IsEmpty();
        await Assert.That(output).IsEqualTo(
            $"""
            accepted: {At("A.expected.txt")}
            accepted: {At("Wire.expected.bin")}
            accepted: {At("sub", "B.expected.txt")}

            """);
        await Assert.That(File.ReadAllText(At("A.expected.txt"))).IsEqualTo("new");
        await Assert.That(File.ReadAllText(At("sub", "B.expected.txt"))).IsEqualTo("first");
        await Assert.That(File.ReadAllBytes(At("Wire.expected.bin"))).IsEquivalentTo(new byte[] { 1, 2 }, CollectionOrdering.Matching);
        await Assert.That(Directory.GetFiles(_directory, "*.received.*", SearchOption.AllDirectories)).IsEmpty();
    }

    [Test]
    public async Task Accept_SingleFile_LeavesOtherSnapshotsAlone()
    {
        Write("new", "A.received.txt");
        Write("new", "B.received.txt");

        (int exitCode, string output, _) = Run("accept", "A.expected.txt");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo($"accepted: {At("A.expected.txt")}\n");
        await Assert.That(File.Exists(At("B.received.txt"))).IsTrue();
        await Assert.That(File.Exists(At("B.expected.txt"))).IsFalse();
    }

    [Test]
    public async Task Accept_NoReceivedFiles_SaysSo()
    {
        (int exitCode, string output, _) = Run("accept");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).IsEqualTo("No received files found.\n");
    }

    [Test]
    public async Task Accept_ExpectedCannotBeWritten_IsAnIoError()
    {
        Write("new", "A.received.txt");
        Directory.CreateDirectory(At("A.expected.txt"));   // A directory is in the way

        (int exitCode, _, string error) = Run("accept");

        await Assert.That(exitCode).IsEqualTo(2);
        await Assert.That(error).StartsWith("snapit: ");
        await Assert.That(error).DoesNotContain("Usage:");
        await Assert.That(File.Exists(At("A.received.txt"))).IsTrue();
    }
}
