using System.Text;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>
/// A stream is read from its current position, and a seekable stream that is already at its end is
/// rejected at the call (design.md §5).
/// </summary>
public class StreamPositionTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    /// <summary>Every Stream input. The call must throw at once, so the builder is not converted to a Task.</summary>
    public static IEnumerable<Func<(string Name, Action<Stream, SnapshotTarget> Snap)>> StreamInputs()
    {
        yield return () => ("Snap(Stream)", (stream, target) => _ = SnapFactory.Create(stream, target));
        yield return () => ("Snap(Stream, Encoding)", (stream, target) => _ = SnapFactory.Create(stream, Encoding.Latin1, target));
        yield return () => ("SnapJson(Stream)", (stream, target) => _ = SnapFactory.CreateJson(stream, SnapJsonOptions.None, target));
        yield return () => ("SnapBinary(Stream)", (stream, target) => _ = SnapFactory.CreateBinary(stream, target));
    }

    /// <summary>What a test does when it forgets <c>Position = 0</c>: write the content, then snapshot.</summary>
    private static MemoryStream WrittenStream(string content)
    {
        MemoryStream stream = new();
        stream.Write(Encoding.UTF8.GetBytes(content));
        return stream;
    }

    [Test]
    [MethodDataSource(nameof(StreamInputs))]
    public async Task SeekableStreamAtItsEnd_ThrowsAtTheCall_AndIsNotDisposed(string name, Action<Stream, SnapshotTarget> snap)
    {
        MemoryStream stream = WrittenStream("[1,2]");

        ArgumentException? error = await Assert.That(() => snap(stream, Target)).Throws<ArgumentException>();

        await Assert.That(error!.Message).Contains("position 5 of 5");
        await Assert.That(error.Message).Contains("Position = 0");
        // The caller still owns the stream and can pass it again
        await Assert.That(stream.CanRead).IsTrue();
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task ParameterName_IsTheOneOfThePublicMethod()
    {
        ArgumentException? text = await Assert.That(() => { _ = SnapFactory.Create(WrittenStream("a"), Target); }).Throws<ArgumentException>();
        ArgumentException? json = await Assert.That(() => { _ = SnapFactory.CreateJson(WrittenStream("1"), SnapJsonOptions.None, Target); }).Throws<ArgumentException>();

        await Assert.That(text!.ParamName).IsEqualTo("utf8");
        await Assert.That(json!.ParamName).IsEqualTo("utf8Json");
    }

    [Test]
    public async Task StreamAtItsEnd_WorksAfterThePositionIsSet()
    {
        MemoryStream stream = WrittenStream("content");
        stream.Position = 0;

        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create(stream, Target));

        await Assert.That(File.ReadAllText(Target.ReceivedPath)).IsEqualTo("content");
        await Assert.That(stream.CanRead).IsFalse();   // Read and disposed
    }

    [Test]
    public async Task StreamInTheMiddle_IsReadFromItsPosition_NotFromTheStart()
    {
        MemoryStream text = new(Encoding.UTF8.GetBytes("header\nbody")) { Position = 7 };
        MemoryStream binary = new([1, 2, 3, 4]) { Position = 3 };

        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create(text, Target));
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.CreateBinary(binary, Target).WithCaseName("bin"));

        await Assert.That(File.ReadAllText(Target.ReceivedPath)).IsEqualTo("body");
        await Assert.That(File.ReadAllBytes(Path.Combine(_dir, "MyTest.Method@bin.received.bin"))).IsEquivalentTo(new byte[] { 4 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task EmptyStream_IsAValidEmptySnapshot()
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create(new MemoryStream(), Target));
        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.CreateBinary(new MemoryStream(), Target).WithCaseName("bin"));

        await Assert.That(File.ReadAllText(Target.ReceivedPath)).IsEqualTo("");
        await Assert.That(new FileInfo(Path.Combine(_dir, "MyTest.Method@bin.received.bin")).Length).IsEqualTo(0);
    }

    [Test]
    public async Task StreamThatCannotSeek_IsNotChecked()
    {
        // Nothing left to read, but the stream cannot say so: this is an empty snapshot, as before
        ForwardOnlyStream stream = new(WrittenStream("content"));

        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create(stream, Target));

        await Assert.That(File.ReadAllText(Target.ReceivedPath)).IsEqualTo("");
    }

    [Test]
    public async Task PipeReader_IsNotChecked()
    {
        System.IO.Pipelines.PipeReader reader = System.IO.Pipelines.PipeReader.Create(new MemoryStream(Encoding.UTF8.GetBytes("piped")));

        await Assert.ThrowsAsync<SnapshotMismatchException>(() => SnapFactory.Create(reader, Target));

        await Assert.That(File.ReadAllText(Target.ReceivedPath)).IsEqualTo("piped");
    }

    /// <summary>Reads from the inner stream but reports that it cannot seek, like a network stream.</summary>
    private sealed class ForwardOnlyStream(Stream inner) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
