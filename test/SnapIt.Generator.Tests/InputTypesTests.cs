using Microsoft.CodeAnalysis;

namespace SnapIt.Generator.Tests;

/// <summary>Every Snap overload is intercepted with code that compiles (design.md §5), and SNAP002.</summary>
public class InputTypesTests
{
    [Test]
    public async Task AllOverloads_AreIntercepted()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            using System.Collections.Generic;
            using System.Text.Json.Serialization.Metadata;

            public record Person(string Name);

            // Stands in for a source-generated context (the in-memory compilation has no JSON generator)
            public static class PersonContext
            {
                public static class Default
                {
                    public static JsonTypeInfo<Person> Person => null!;
                }
            }

            public class MyTest
            {
                [TUnit.Core.Test] public Task Text() => Snap("x");
                [TUnit.Core.Test] public Task Chars() => Snap("x".AsSpan());
                [TUnit.Core.Test] public Task Utf8() => Snap("x"u8);
                [TUnit.Core.Test] public Task Fragments() => Snap(new List<string> { "a", "b" });
                [TUnit.Core.Test] public Task CharMemory() => Snap(new[] { "a".AsMemory() });
                [TUnit.Core.Test] public Task ByteMemory() => Snap(new[] { new ReadOnlyMemory<byte>([1]) });
                [TUnit.Core.Test] public Task Object() => Snap(new Person("a"));
                [TUnit.Core.Test] public Task Json() => Snap(new Person("a"), PersonContext.Default.Person);
                [TUnit.Core.Test] public Task Lines() => SnapLines(["a", "b"]);
                [TUnit.Core.Test] public Task Sequence() => Snap(new System.Buffers.ReadOnlySequence<byte>(new byte[] { 1 }));
                [TUnit.Core.Test] public Task JsonReader() => Snap(new System.Text.Json.Utf8JsonReader("{}"u8));
                [TUnit.Core.Test] public Task Interpolated() => Snap($"n={1.5}");
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedCodeWarnings).IsEmpty();
        await Snap(result.GeneratedSource!);
    }

    [Test]
    public async Task AsyncOverloads_AreIntercepted()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            using System.Collections.Generic;
            using System.IO;

            public class MyTest
            {
                static async IAsyncEnumerable<string> Strings() { await Task.Yield(); yield return "a"; }
                static async IAsyncEnumerable<ReadOnlyMemory<char>> Chars() { await Task.Yield(); yield return "a".AsMemory(); }
                static async IAsyncEnumerable<ReadOnlyMemory<byte>> Bytes() { await Task.Yield(); yield return new byte[] { 1 }; }

                [TUnit.Core.Test] public Task AsyncStrings() => Snap(Strings());
                [TUnit.Core.Test] public Task AsyncChars() => Snap(Chars());
                [TUnit.Core.Test] public Task AsyncBytes() => Snap(Bytes()).Split();
                [TUnit.Core.Test] public Task Stream() => Snap(new MemoryStream());
                [TUnit.Core.Test] public async Task Reader() => await Snap(new StringReader("x")).WithCancellation(default);
                [TUnit.Core.Test] public Task Pipe() => Snap(new System.IO.Pipelines.Pipe().Reader).From("a");
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedCodeWarnings).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("Snap3(global::System.IO.Stream arg0)");
        await Assert.That(result.GeneratedSource!).Contains("Snap4(global::System.IO.TextReader arg0)");
        await Assert.That(result.GeneratedSource!).Contains("Snap5(global::System.IO.Pipelines.PipeReader arg0)");
    }

    [Test]
    public async Task JsonOverload_IsIntercepted_WhenTypeInfoComesFromAnotherGenerator()
    {
        // PersonContext.Default does not exist yet: the System.Text.Json generator adds it later
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public record Person(string Name);

            public partial class PersonContext : System.Text.Json.Serialization.JsonSerializerContext;

            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Json() => Snap(new Person("a"), PersonContext.Default.Person);
            }
            """);

        await Assert.That(result.GeneratedSource!).Contains(
            "Snap0(global::Person arg0, global::System.Text.Json.Serialization.Metadata.JsonTypeInfo<global::Person> arg1)");
    }

    [Test]
    public async Task InterpolatedString_UsesHandlerOverload_AndChainsCompile()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method(double value) => Snap($"{value,8:F2}").Split().WithCaseName($"v{value}");
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedCodeWarnings).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("Snap0(ref global::SnapIt.InvariantInterpolatedStringHandler arg0)");
        await Assert.That(result.GeneratedSource!).Contains("SnapFactory.Create(ref arg0, ");
    }

    [Test]
    public async Task ConstantInterpolatedString_UsesStringOverload()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                const string Name = "b";

                [TUnit.Core.Test]
                public Task Method() => Snap($"a{Name}");
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("Snap0(string arg0)");
    }

    [Test]
    public async Task ListOfStrings_UsesFragmentsOverload_NotObject()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap(new System.Collections.Generic.List<string>());
            }
            """);

        await Assert.That(result.GeneratedSource!).Contains("Snap0(global::System.Collections.Generic.IEnumerable<string> arg0)");
        // Not SNAP002 (object), only the reminder that the elements are joined
        await Assert.That(result.GeneratorDiagnostics.Select(d => d.Id)).IsEquivalentTo(["SNAP010"]);
    }

    [Test]
    [Arguments("class Plain { }", "new Plain()")]
    [Arguments("struct PlainStruct { }", "new PlainStruct()")]
    [Arguments("", "new int[] { 1 }")]
    public async Task ValueWithoutToString_ReportsSnap002(string declaration, string value)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            {{declaration}}
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap({{value}});
            }
            """);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("SNAP002");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Warning);
        // A warning only: the call is still intercepted
        await Assert.That(result.GeneratedSource).IsNotNull();
    }

    [Test]
    [Arguments("record Rec(int A);", "new Rec(1)")]
    [Arguments("class WithToString { public override string ToString() => \"x\"; }", "new WithToString()")]
    [Arguments("class Derived : System.Exception { }", "new Derived()")]
    [Arguments("enum Color { Red }", "Color.Red")]
    [Arguments("", "42")]
    [Arguments("", "(object)new int[0]")]
    [Arguments("", "(System.IComparable)42")]
    [Arguments("", "new { A = 1 }")]
    [Arguments("", "(1, \"a\")")]
    public async Task ValueWithToString_OrUnknownType_DoesNotReportSnap002(string declaration, string value)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            {{declaration}}
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap({{value}});
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
    }
}
