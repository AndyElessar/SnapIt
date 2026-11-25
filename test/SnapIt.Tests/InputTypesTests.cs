using System.Text;
using System.Text.Json.Serialization;
using SnapIt.Internal;

namespace SnapIt.Tests;

public record Person(string Name, int Age);

[JsonSerializable(typeof(Person))]
public partial class PersonContext : JsonSerializerContext;

/// <summary>Every SnapFactory input (design.md §5).</summary>
public class InputTypesTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    /// <summary>Runs the snapshot (it fails because there is no expected file) and returns the received content.</summary>
    private async Task<string> Received(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllText(Target.ReceivedPath);
    }

    [Test]
    public async Task Utf8Bytes_AreDecoded_AndBomIsIgnored()
    {
        byte[] bytes = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("中文 text")];

        string received = await Received(() => SnapFactory.Create((ReadOnlySpan<byte>)bytes, Target));

        await Assert.That(received).IsEqualTo("中文 text");
    }

    [Test]
    public async Task StringFragments_AreConcatenated()
    {
        string received = await Received(() => SnapFactory.Create(new List<string> { "Hel", "lo", " world" }, Target));

        await Assert.That(received).IsEqualTo("Hello world");
    }

    [Test]
    public async Task CharMemoryFragments_AreConcatenated()
    {
        ReadOnlyMemory<char>[] fragments = ["ab".AsMemory(), "cd".AsMemory(1)];

        string received = await Received(() => SnapFactory.Create(fragments, Target));

        await Assert.That(received).IsEqualTo("abd");
    }

    [Test]
    public async Task Utf8Fragments_DecodeCharactersSplitAcrossFragments()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("中文");   // 3 bytes per character
        ReadOnlyMemory<byte>[] fragments = [bytes.AsMemory(0, 2), bytes.AsMemory(2, 3), bytes.AsMemory(5)];

        string received = await Received(() => SnapFactory.Create(fragments, Target));

        await Assert.That(received).IsEqualTo("中文");
    }

    [Test]
    public async Task Object_UsesToString()
    {
        string received = await Received(() => SnapFactory.Create((object)new Person("Ann", 30), Target));

        await Assert.That(received).IsEqualTo("Person { Name = Ann, Age = 30 }");
    }

    [Test]
    public async Task NullObject_IsTheTextNull()
    {
        string received = await Received(() => SnapFactory.Create((object?)null, Target));

        await Assert.That(received).IsEqualTo("null");
    }

    [Test]
    public async Task Json_IsIndented_AndKeepsNonAsciiText()
    {
        string received = await Received(() => SnapFactory.Create(new Person("安", 30), PersonContext.Default.Person, Target));

        await Assert.That(received).IsEqualTo("""
            {
              "Name": "安",
              "Age": 30
            }
            """.ReplaceLineEndings("\n"));
    }

    [Test]
    public async Task Lines_AreOneElementPerLine_AndSupportLineFilters()
    {
        string received = await Received(() => SnapFactory.CreateLines(["a", "skip", "b", "c"], Target)
            .Exclude(l => l.SequenceEqual("skip"))
            .To(l => l.SequenceEqual("b")));

        await Assert.That(received).IsEqualTo("a\nb");
    }
}
