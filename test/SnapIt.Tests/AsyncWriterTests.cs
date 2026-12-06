using System.Globalization;
using System.Text;
using SnapIt.Internal;

namespace SnapIt.Tests;

/// <summary>Asynchronous writers for text and binary snapshots (design.md §5.4, §6.4).</summary>
public class AsyncWriterTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method");

    private string TextPath => Path.Combine(_dir, "MyTest.Method.received.txt");

    private string BinaryPath => Path.Combine(_dir, "MyTest.Method.received.bin");

    private async Task<string> ReceivedText(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllText(TextPath);
    }

    private async Task<byte[]> ReceivedBytes(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return File.ReadAllBytes(BinaryPath);
    }

    // Text

    [Test]
    public async Task Text_WriterWritesTheValue_WhenTheSnapshotRuns()
    {
        bool started = false;
        AsyncWholeSnap snap = SnapFactory.Create(
            "héllo 中文",
            async (w, v, ct) =>
            {
                started = true;
                await w.WriteAsync(v.AsMemory(), ct);
                await Task.Yield();
                await w.WriteAsync("\r\nsecond");
            },
            Target);
        bool startedAtTheCall = started;

        string received = await ReceivedText(() => snap);

        await Assert.That(startedAtTheCall).IsFalse();
        await Assert.That(received).IsEqualTo("héllo 中文\nsecond");
    }

    [Test]
    public async Task Text_SynchronousWrites_AndWholeAndLineOperations_Work()
    {
        string received = await ReceivedText(() =>
            SnapFactory.Create(
                3,
                (w, count, _) =>
                {
                    for (int i = 1; i <= count; i++)
                    {
                        w.WriteLine($"line {i}");
                    }

                    return Task.CompletedTask;
                },
                Target)
                .Replace("line", "row")
                .Split()
                .Exclude(Line.EndsWith("2")));

        await Assert.That(received).IsEqualTo("row 1\nrow 3\n");
    }

    [Test]
    public async Task Text_MatchingExpectedFile_Passes_ForContentLargerThanThePipe()
    {
        string line = new string('x', 99) + "\n";
        File.WriteAllText(Path.Combine(_dir, "MyTest.Method.expected.txt"), string.Concat(Enumerable.Repeat(line, 5000)));

        await SnapFactory.Create(
            line,
            async (w, v, ct) =>
            {
                for (int i = 0; i < 5000; i++)
                {
                    await w.WriteAsync(v.AsMemory(), ct);
                }
            },
            Target);

        await Assert.That(Directory.GetFiles(_dir).Length).IsEqualTo(1);
    }

    [Test]
    public async Task Text_UsesTheInvariantCulture_AlsoAfterAnAwait()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            string received = await ReceivedText(() =>
                SnapFactory.Create(
                    1234.5,
                    async (w, v, _) =>
                    {
                        w.Write(v);
                        await Task.Delay(1);
                        w.Write($"|{v}|{w.FormatProvider == CultureInfo.InvariantCulture}");
                    },
                    Target));

            await Assert.That(received).IsEqualTo("1234.5|1234.5|True");
            await Assert.That(CultureInfo.CurrentCulture.Name).IsEqualTo("de-DE");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Test]
    public async Task Text_ToMarker_StopsReading_AndTheWriterStillRunsToItsEnd()
    {
        bool finished = false;

        string received = await ReceivedText(() =>
            SnapFactory.Create(
                new string('y', 1000),
                async (w, v, ct) =>
                {
                    await w.WriteAsync("a STOP b");
                    for (int i = 0; i < 1000; i++)   // 1 MB that nobody reads
                    {
                        await w.WriteAsync(v.AsMemory(), ct);
                    }

                    finished = true;
                },
                Target)
                .To("STOP"));

        await Assert.That(received).IsEqualTo("a STOP");
        await Assert.That(finished).IsTrue();
    }

    [Test]
    public async Task Text_WriterException_FailsTheSnapshot_Unwrapped_AndLeavesNoReceivedFile()
    {
        File.WriteAllText(TextPath, "old");   // From an earlier run
        InvalidOperationException error = new("boom");

        Exception? thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SnapFactory.Create(
                1,
                async (w, _, _) =>
                {
                    await w.WriteAsync("partial");
                    await w.FlushAsync();
                    throw error;
                },
                Target));

        await Assert.That(thrown).IsSameReferenceAs(error);
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task Text_Cancellation_ReachesTheWriter()
    {
        File.WriteAllText(TextPath, "old");   // From an earlier run
        WriterSignals signals = new();
        using CancellationTokenSource cts = new();

        Task snapshot = SnapFactory.Create(1, (_, _, ct) => signals.WaitForCancellation(ct), Target).WithCancellation(cts.Token);
        await signals.Started;
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => snapshot);
        await signals.Cancelled;   // The token of the writer is the one that was cancelled
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    /// <summary>
    /// A writer that waits until its token is cancelled. The test cancels after the writer has
    /// started, and then waits for the token of the writer, so neither depends on timing.
    /// </summary>
    private sealed class WriterSignals
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        public Task Cancelled => _cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));

        public Task WaitForCancellation(CancellationToken ct)
        {
            ct.Register(() => _cancelled.TrySetResult());
            _started.TrySetResult();
            return Task.Delay(Timeout.Infinite, ct);
        }
    }

    [Test]
    public async Task Text_WriterThatOnlyWritesSynchronously_DoesNotBlockTheSnapshot()
    {
        // More than the pipe holds: on the thread of the snapshot, this writer would wait for a
        // reader that never runs
        string line = new string('x', 99) + "\n";

        string received = await ReceivedText(() =>
            SnapFactory.Create(
                line,
                (w, v, _) =>
                {
                    for (int i = 0; i < 5000; i++)
                    {
                        w.Write(v);
                    }

                    w.Flush();
                    return Task.CompletedTask;
                },
                Target));

        await Assert.That(received.Length).IsEqualTo(500_000);
    }

    [Test]
    public async Task Text_WriterThatIgnoresTheToken_DoesNotHoldACancelledSnapshot()
    {
        TaskCompletionSource never = new();
        using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(50));

        Task snapshot = SnapFactory.Create(1, (_, _, _) => never.Task, Target).WithCancellation(cts.Token);
        Task finished = await Task.WhenAny(snapshot, Task.Delay(TimeSpan.FromSeconds(10)));

        await Assert.That(finished).IsSameReferenceAs(snapshot);
        await Assert.ThrowsAsync<OperationCanceledException>(() => snapshot);
        never.SetResult();   // Let the abandoned writer end
    }

    [Test]
    public async Task Text_WriterException_AfterAToMarkerStoppedReading_StillFailsTheSnapshot()
    {
        InvalidOperationException error = new("boom");

        Exception? thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SnapFactory.Create(
                new string('y', 1000),
                async (w, v, ct) =>
                {
                    await w.WriteAsync("a STOP b");
                    for (int i = 0; i < 1000; i++)   // 1 MB: more than the pipe holds, so reading has stopped by now
                    {
                        await w.WriteAsync(v.AsMemory(), ct);
                    }

                    throw error;
                },
                Target)
                .To("STOP"));

        await Assert.That(thrown).IsSameReferenceAs(error);
    }

    [Test]
    public async Task Text_ALoneSurrogate_BecomesTheReplacementCharacter_AndMatchesAfterAccepting()
    {
        string received = await ReceivedText(() => SnapFactory.Create("a\uD83Db", (w, v, _) => w.WriteAsync(v), Target));
        File.Move(TextPath, Path.Combine(_dir, "MyTest.Method.expected.txt"));

        await SnapFactory.Create("a\uD83Db", (w, v, _) => w.WriteAsync(v), Target);

        await Assert.That(received).IsEqualTo($"a{ExpectedComparer.ReplacementChar}b");
    }

    [Test]
    public async Task Text_NullWriterThrowsAtOnce_ANullValueIsPassedOn_AndWritingNothingIsEmpty()
    {
        await Assert.That(() => { _ = SnapFactory.Create(1, (AsyncSnapWriter<int>)null!, Target); }).Throws<ArgumentNullException>();

        string nullValue = await ReceivedText(() =>
            SnapFactory.Create((string?)null, (w, v, _) => w.WriteAsync(v is null ? "was null" : "was not"), Target));
        string nothing = await ReceivedText(() => SnapFactory.Create(1, (_, _, _) => Task.CompletedTask, Target));

        await Assert.That(nullValue).IsEqualTo("was null");
        await Assert.That(nothing).IsEqualTo("");
    }

    // Binary

    [Test]
    public async Task Binary_WriterWritesTheValue_WhenTheSnapshotRuns()
    {
        bool started = false;
        AsyncBinarySnap snap = SnapFactory.CreateBinary(
            new byte[] { 1, 0, 2, 255 },
            async (s, v, ct) =>
            {
                started = true;
                await s.WriteAsync(v.AsMemory(0, 2), ct);
                await Task.Yield();
                s.Write(v, 2, 2);
            },
            Target);
        bool startedAtTheCall = started;

        byte[] received = await ReceivedBytes(() => snap);

        await Assert.That(startedAtTheCall).IsFalse();
        await Assert.That(received).IsEquivalentTo(new byte[] { 1, 0, 2, 255 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Binary_MatchingExpectedFile_Passes_ForContentLargerThanThePipe()
    {
        byte[] content = new byte[500_000];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(Path.Combine(_dir, "MyTest.Method.expected.bin"), content);

        await SnapFactory.CreateBinary(
            content,
            async (s, v, ct) =>
            {
                for (int offset = 0; offset < v.Length; offset += 10_000)
                {
                    await s.WriteAsync(v.AsMemory(offset, 10_000), ct);
                }
            },
            Target);

        await Assert.That(Directory.GetFiles(_dir).Length).IsEqualTo(1);
    }

    [Test]
    public async Task Binary_WriterMayDisposeTheStream()
    {
        byte[] received = await ReceivedBytes(() =>
            SnapFactory.CreateBinary(
                "abc",
                async (s, v, ct) =>
                {
                    await using StreamWriter text = new(s, new UTF8Encoding(false));
                    await text.WriteAsync(v.AsMemory(), ct);
                },
                Target));

        await Assert.That(received).IsEquivalentTo("abc"u8.ToArray(), CollectionOrdering.Matching);
    }

    [Test]
    public async Task Binary_WriterException_FailsTheSnapshot_Unwrapped_AndLeavesNoReceivedFile()
    {
        File.WriteAllBytes(BinaryPath, [9]);   // From an earlier run
        InvalidOperationException error = new("boom");

        Exception? thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SnapFactory.CreateBinary(
                1,
                async (s, _, ct) =>
                {
                    await s.WriteAsync(new byte[] { 1, 2, 3 }, ct);
                    throw error;
                },
                Target));

        await Assert.That(thrown).IsSameReferenceAs(error);
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task Binary_WriterThatThrowsAtOnce_FailsTheSnapshot()
    {
        InvalidOperationException error = new("boom");

        Exception? thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SnapFactory.CreateBinary(1, (_, _, _) => throw error, Target));

        await Assert.That(thrown).IsSameReferenceAs(error);
    }

    [Test]
    public async Task Binary_Cancellation_ReachesTheWriter()
    {
        File.WriteAllBytes(BinaryPath, [9]);   // From an earlier run
        WriterSignals signals = new();
        using CancellationTokenSource cts = new();

        Task snapshot = SnapFactory.CreateBinary(1, (_, _, ct) => signals.WaitForCancellation(ct), Target).WithCancellation(cts.Token);
        await signals.Started;
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => snapshot);
        await signals.Cancelled;
        await Assert.That(Directory.GetFiles(_dir)).IsEmpty();
    }

    [Test]
    public async Task Binary_WriterThatOnlyWritesSynchronously_DoesNotBlockTheSnapshot()
    {
        byte[] content = new byte[500_000];
        Random.Shared.NextBytes(content);

        byte[] received = await ReceivedBytes(() =>
            SnapFactory.CreateBinary(
                content,
                (s, v, _) =>
                {
                    s.Write(v);
                    return Task.CompletedTask;
                },
                Target));

        await Assert.That(received).IsEquivalentTo(content, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Binary_WriterThatIgnoresTheToken_DoesNotHoldACancelledSnapshot()
    {
        TaskCompletionSource never = new();
        using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(50));

        Task snapshot = SnapFactory.CreateBinary(1, (_, _, _) => never.Task, Target).WithCancellation(cts.Token);
        Task finished = await Task.WhenAny(snapshot, Task.Delay(TimeSpan.FromSeconds(10)));

        await Assert.That(finished).IsSameReferenceAs(snapshot);
        await Assert.ThrowsAsync<OperationCanceledException>(() => snapshot);
        never.SetResult();   // Let the abandoned writer end
    }

    [Test]
    public async Task Binary_NullWriterThrowsAtOnce_AndWritingNothingIsEmpty()
    {
        await Assert.That(() => { _ = SnapFactory.CreateBinary(1, (AsyncSnapBinaryWriter<int>)null!, Target); }).Throws<ArgumentNullException>();

        byte[] nothing = await ReceivedBytes(() => SnapFactory.CreateBinary(1, (_, _, _) => Task.CompletedTask, Target));

        await Assert.That(nothing).IsEmpty();
    }

    [Test]
    public async Task Binary_DoesNotChangeTheCulture()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            byte[] received = await ReceivedBytes(() =>
                SnapFactory.CreateBinary(1.5, (s, v, ct) => s.WriteAsync(Encoding.UTF8.GetBytes(v.ToString()), ct).AsTask(), Target));

            await Assert.That(received).IsEquivalentTo("1,5"u8.ToArray(), CollectionOrdering.Matching);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
