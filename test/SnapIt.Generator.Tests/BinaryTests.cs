namespace SnapIt.Generator.Tests;

/// <summary>SnapBinary is intercepted and checked like Snap (design.md §4, §6.4).</summary>
public class BinaryTests
{
    [Test]
    public async Task AllOverloads_AreIntercepted()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            using System.Buffers;
            using System.Collections.Generic;
            using System.IO;

            public record Person(string Name);

            public class MyTest
            {
                static IAsyncEnumerable<ReadOnlyMemory<byte>> Source => null!;

                [TUnit.Core.Test] public Task Array() => SnapBinary(new byte[] { 1 });
                [TUnit.Core.Test] public Task Span() => SnapBinary("x"u8).WithCaseName("a");
                [TUnit.Core.Test] public Task Sequence() => SnapBinary(new ReadOnlySequence<byte>(new byte[] { 1 }));
                [TUnit.Core.Test] public Task Writer() => SnapBinary(new Person("a"), (w, p) => w.Write("x"u8));
                [TUnit.Core.Test] public async Task Stream() => await SnapBinary(new MemoryStream()).WithCancellation(default);
                [TUnit.Core.Test] public Task Memory() => SnapBinary(new byte[] { 1 }.AsMemory());
                [TUnit.Core.Test] public Task Segment() => SnapBinary(new System.ArraySegment<byte>(new byte[] { 1 }));
                [TUnit.Core.Test] public Task Fragments() => SnapBinary(new List<ReadOnlyMemory<byte>>());
                [TUnit.Core.Test] public Task Pipe() => SnapBinary(System.IO.Pipelines.PipeReader.Create(new MemoryStream()));
                [TUnit.Core.Test] public Task AsyncFragments() => SnapBinary(Source);
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedCodeWarnings).IsEmpty();
        await Snap(result.GeneratedSource!).Replace(GeneratorHarness.LocationData);
    }

    [Test]
    public async Task WriterOverload_IsIntercepted_WhenTheLambdaUsesCodeFromAnotherGenerator()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public record Person(string Name);

            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => SnapBinary(new Person("a"), (w, p) => Generated.Write(w, p));
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains(
            "public static global::SnapIt.BinarySnap Snap0(global::Person arg0, global::SnapIt.SnapBinaryWriter<global::Person> arg1)");
        await Assert.That(result.GeneratedSource!).Contains("SnapFactory.CreateBinary(arg0, arg1, ");
    }

    [Test]
    [Arguments("public Task Helper() => SnapBinary(new byte[0]);", "SNAP001", "SnapBinary is called outside a test method")]
    [Arguments("public Task Helper() => SnapLines([\"a\"]);", "SNAP001", "SnapLines is called outside a test method")]
    [Arguments("[TUnit.Core.Test] public void M() { SnapBinary(new byte[0]); }", "SNAP009", "The result of this SnapBinary call")]
    [Arguments("[TUnit.Core.Test] public async Task M() { await Snap(\"x\"); await SnapBinary(new byte[0]); }", "SNAP003", "this SnapBinary call would use the same snapshot file")]
    [Arguments("[TUnit.Core.Test] public Task M() => SnapBinary(new Missing());", "SNAP006", "SnapIt cannot tell which SnapBinary overload this call uses")]
    [Arguments("""
        [TUnit.Core.Test] public Task Binary() => SnapBinary(new byte[0]).WithName("Same");
        [TUnit.Core.Test] public Task Text() => Snap("x").WithName("Same");
        """, "SNAP007", "is also used by the SnapBinary call at")]
    public async Task Diagnostics_CoverEveryEntryPoint_AndNameTheCalledMethod(string members, string id, string message)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public class MyTest
            {
                {{members}}
            }
            """);

        await Assert.That(result.GeneratorDiagnostics.Select(d => d.Id).Distinct()).IsEquivalentTo([id], CollectionOrdering.Matching);
        await Assert.That(result.GeneratorDiagnostics.Select(d => d.GetMessage())).Contains(m => m.Contains(message));
    }
}
