using Microsoft.CodeAnalysis;

namespace SnapIt.Generator.Tests;

/// <summary>Every Snap overload is intercepted with code that compiles (design.md §5), SNAP002 and SNAP014.</summary>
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
                [TUnit.Core.Test] public Task Error() => Snap(new System.InvalidOperationException("a"));
                [TUnit.Core.Test] public Task Json() => SnapJson(new Person("a"), PersonContext.Default.Person);
                [TUnit.Core.Test] public Task Lines() => SnapLines(["a", "b"]);
                [TUnit.Core.Test] public Task Sequence() => Snap(new System.Buffers.ReadOnlySequence<byte>(new byte[] { 1 }));
                [TUnit.Core.Test] public Task JsonReader() => SnapJson(new System.Text.Json.Utf8JsonReader("{}"u8));
                [TUnit.Core.Test] public Task Interpolated() => Snap($"n={1.5}");
                [TUnit.Core.Test] public Task Writer() => Snap(new Person("a"), (w, p) => w.Write(p.Name));
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedCodeWarnings).IsEmpty();
        await Snap(result.GeneratedSource!).Replace(GeneratorHarness.LocationData);
    }

    [Test]
    [Arguments("new byte[] { 1 }.AsMemory()")]
    [Arguments("new ReadOnlyMemory<byte>(new byte[] { 1 })")]
    public async Task ByteMemory_BindsToItsOwnOverload_NotToObject(string argument)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public class MyTest
            {
                [TUnit.Core.Test] public Task Memory() => Snap({{argument}});
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("(global::System.ReadOnlyMemory<byte> arg0)");
    }

    [Test]
    [Arguments("(w, p) => w.Write(p.Id)")]
    [Arguments("Write")]
    [Arguments("Field")]
    [Arguments("new SnapIt.SnapWriter<Plain>(Write)")]
    public async Task WriterOverload_IsIntercepted_WithoutSnap002(string writer)
    {
        // Plain does not override ToString: Snap(new Plain()) would report SNAP002
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            using System.IO;

            public class Plain { public int Id; }

            public class MyTest
            {
                static void Write(TextWriter w, Plain p) => w.Write(p.Id);
                static readonly SnapIt.SnapWriter<Plain> Field = Write;

                [TUnit.Core.Test]
                public Task Method() => Snap(new Plain(), {{writer}}).Split();
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("Snap0(global::Plain arg0, global::SnapIt.SnapWriter<global::Plain> arg1)");
        await Assert.That(result.GeneratedSource!).Contains("SnapFactory.Create(arg0, arg1, ");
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
    public async Task EncodingOverloads_AreIntercepted()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            using System.Buffers;
            using System.Collections.Generic;
            using System.IO;
            using System.IO.Pipelines;
            using System.Text;

            public class MyTest
            {
                static async IAsyncEnumerable<ReadOnlyMemory<byte>> Bytes() { await Task.Yield(); yield return new byte[] { 1 }; }

                [TUnit.Core.Test] public Task Array() => Snap(new byte[] { 1 }, Encoding.Latin1);
                [TUnit.Core.Test] public Task Memory() => Snap(new byte[] { 1 }.AsMemory(), Encoding.Latin1);
                [TUnit.Core.Test] public Task Sequence() => Snap(new ReadOnlySequence<byte>(new byte[] { 1 }), Encoding.Latin1);
                [TUnit.Core.Test] public Task Fragments() => Snap(new List<ReadOnlyMemory<byte>>(), Encoding.Latin1);
                [TUnit.Core.Test] public Task AsyncFragments() => Snap(Bytes(), Encoding.Latin1);
                [TUnit.Core.Test] public Task Stream() => Snap(new MemoryStream(), Encoding.Latin1).Split().Include(l => l.IsEmpty);
                [TUnit.Core.Test] public Task Pipe() => Snap(new Pipe().Reader, Encoding.Latin1);
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedCodeWarnings).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("(global::System.ReadOnlySpan<byte> arg0, global::System.Text.Encoding arg1)");
        await Assert.That(result.GeneratedSource!).Contains("(global::System.ReadOnlyMemory<byte> arg0, global::System.Text.Encoding arg1)");
        await Assert.That(result.GeneratedSource!).Contains("(global::System.IO.Stream arg0, global::System.Text.Encoding arg1)");
        await Assert.That(result.GeneratedSource!).Contains("SnapFactory.Create(arg0, arg1, ");
    }

    [Test]
    public async Task JsonOverloads_AreIntercepted_WithAndWithoutOptions()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            using System.IO;
            using System.Text.Json;
            using System.Text.Json.Serialization.Metadata;
            using SnapIt;

            public record Person(string Name);

            public class MyTest
            {
                static JsonTypeInfo<Person> Info => null!;

                [TUnit.Core.Test] public Task Text() => SnapJson("{}");
                [TUnit.Core.Test] public Task TextSorted() => SnapJson("{}", SnapJsonOptions.SortKeys);
                [TUnit.Core.Test] public Task Utf8() => SnapJson("{}"u8);
                [TUnit.Core.Test] public Task Array() => SnapJson(new byte[] { 1 }, SnapJsonOptions.SortKeys);
                [TUnit.Core.Test] public Task Reader() => SnapJson(new Utf8JsonReader("{}"u8), SnapJsonOptions.SortKeys).From("{");
                [TUnit.Core.Test] public Task Value() => SnapJson(new Person("a"), Info, SnapJsonOptions.SortKeys);
                [TUnit.Core.Test] public Task Stream() => SnapJson(new MemoryStream());
                [TUnit.Core.Test] public async Task StreamSorted() => await SnapJson(new MemoryStream(), SnapJsonOptions.SortKeys).WithCancellation(default);
                [TUnit.Core.Test] public Task Memory() => SnapJson(new byte[] { 1 }.AsMemory());
                [TUnit.Core.Test] public Task Segment() => SnapJson(new System.ArraySegment<byte>(new byte[] { 1 })).WithCaseName("span");
                [TUnit.Core.Test] public Task Sequence() => SnapJson(new System.Buffers.ReadOnlySequence<byte>(new byte[] { 1 }), SnapJsonOptions.SortKeys);
                [TUnit.Core.Test] public Task Pipe() => SnapJson(System.IO.Pipelines.PipeReader.Create(new MemoryStream()));
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedCodeWarnings).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("(string arg0, global::SnapIt.SnapJsonOptions arg1)");
        await Assert.That(result.GeneratedSource!).Contains("(global::System.ReadOnlySpan<byte> arg0, global::SnapIt.SnapJsonOptions arg1)");
        await Assert.That(result.GeneratedSource!).Contains("(global::System.Text.Json.Utf8JsonReader arg0, global::SnapIt.SnapJsonOptions arg1)");
        await Assert.That(result.GeneratedSource!).Contains("(global::System.IO.Stream arg0, global::SnapIt.SnapJsonOptions arg1)");
        await Assert.That(result.GeneratedSource!).Contains("(global::System.ReadOnlyMemory<byte> arg0, global::SnapIt.SnapJsonOptions arg1)");
        await Assert.That(result.GeneratedSource!).Contains("(global::System.Buffers.ReadOnlySequence<byte> arg0, global::SnapIt.SnapJsonOptions arg1)");
        await Assert.That(result.GeneratedSource!).Contains("(global::System.IO.Pipelines.PipeReader arg0, global::SnapIt.SnapJsonOptions arg1)");
        await Assert.That(result.GeneratedSource!).Contains("SnapFactory.CreateJson(arg0, arg1, arg2, ");
    }

    [Test]
    [Arguments("SnapJson(new Person(\"a\"), PersonContext.Default.Person)")]
    [Arguments("SnapJson(new Person(\"a\"), PersonContext.Default.Person, SnapIt.SnapJsonOptions.SortKeys)")]
    public async Task JsonOverload_IsIntercepted_WhenTypeInfoComesFromAnotherGenerator(string snap)
    {
        // PersonContext.Default does not exist yet: the System.Text.Json generator adds it later
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public record Person(string Name);

            public partial class PersonContext : System.Text.Json.Serialization.JsonSerializerContext;

            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Json() => {{snap}};
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains(
            "Snap0(global::Person arg0, global::System.Text.Json.Serialization.Metadata.JsonTypeInfo<global::Person> arg1, global::SnapIt.SnapJsonOptions arg2)");
    }

    [Test]
    public async Task JsonCall_WithoutAName_OrDiscarded_ReportsTheMethodName()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class Helper
            {
                public void M() { SnapJson("{}"); }
            }
            """);

        await Assert.That(result.GeneratorDiagnostics.Select(d => d.Id)).IsEquivalentTo(["SNAP001", "SNAP009"], CollectionOrdering.Matching);
        await Assert.That(result.GeneratorDiagnostics.All(d => d.GetMessage().Contains("SnapJson"))).IsTrue();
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
        await Assert.That(diagnostic.GetMessage()).Contains("SnapJson(value, MyJsonContext.Default.MyType)");
        await Assert.That(diagnostic.GetMessage()).Contains("Snap(value, (writer, v) => ...)");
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

    // SNAP014 (design.md §4): an exception in an interpolated string is written with ToString()

    private const string Errors = """
        public class Derived : System.Exception;

        public static class Errors
        {
            public static readonly System.InvalidOperationException Invalid = new("x");
            public static readonly Derived Derived = new();
            public static readonly System.Exception? Nullable = null;
            public static readonly System.Outer.Exception NestedName = new();
            public static readonly System.Exception<int> GenericName = new();
            public static readonly Convertible Convertible = new();
            public static readonly Fragments Fragments = new();
        }

        public class Convertible
        {
            public static implicit operator System.Exception(Convertible value) => new("x");
        }

        public class Fragments : System.Exception, System.Collections.Generic.IEnumerable<string>
        {
            public System.Collections.Generic.IEnumerator<string> GetEnumerator() => throw null!;

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => throw null!;
        }

        // Types that only have the name of System.Exception
        namespace System
        {
            public class Outer { public class Exception { public override string ToString() => "x"; } }
            public class Exception<T> { public override string ToString() => "x"; }
        }
        """;

    [Test]
    [Arguments("$\"error: {Errors.Invalid}\"", "System.InvalidOperationException")]
    [Arguments("$\"{Errors.Derived}\"", "Derived")]
    [Arguments("$\"{Errors.Nullable}\"", "System.Exception")]
    [Arguments("$\"{Errors.Invalid,40}\"", "System.InvalidOperationException")]
    [Arguments("$\"{1}{Errors.Derived}{Errors.Invalid}\"", "Derived")]
    [Arguments("($\"{Errors.Invalid}\")", "System.InvalidOperationException")]
    public async Task ExceptionInInterpolatedString_ReportsSnap014(string value, string type)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap({{value}});
            }

            {{Errors}}
            """);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("SNAP014");
        await Assert.That(diagnostic.GetMessage()).StartsWith($"The interpolated string contains a value of type '{type}', which is an exception");
        await Assert.That(diagnostic.GetMessage()).Contains("for example {e.Message}");
        await Assert.That(diagnostic.GetMessage()).Contains("Snap(e)");
        await Assert.That(diagnostic.GetMessage()).Contains("write {e.ToString()}");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Warning);
        // A warning only: the call is still intercepted
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource).IsNotNull();
    }

    [Test]
    public async Task TypeParameterWithExceptionConstraint_InInterpolatedString_ReportsSnap014()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Check(new System.ArgumentException("x"));

                static Task Check<T>(T? error) where T : System.Exception => Snap($"{error}").WithName("error");
            }
            """);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("SNAP014");
        await Assert.That(diagnostic.GetMessage()).Contains("of type 'T'");
    }

    /// <summary>
    /// The forms that the message of SNAP014 names, an exception that is the argument itself, and
    /// types that only have the name of <c>System.Exception</c>.
    /// </summary>
    [Test]
    [Arguments("Snap($\"{Errors.Invalid.Message}\")")]
    [Arguments("Snap($\"{Errors.Invalid.ToString()}\")")]
    [Arguments("Snap($\"{(object)Errors.Invalid}\")")]
    [Arguments("Snap($\"{Errors.NestedName}{Errors.GenericName}\")")]
    [Arguments("Snap(Errors.Invalid)")]
    [Arguments("Snap(Errors.Invalid.ToString())")]
    [Arguments("Snap((object)Errors.Invalid)")]
    [Arguments("Snap(Errors.Invalid, (writer, v) => writer.Write(v.Message))")]
    [Arguments("Snap(Errors.NestedName)")]
    public async Task ExceptionInAnotherForm_DoesNotReportSnap014(string call)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => {{call}};
            }

            {{Errors}}
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
    }

    /// <summary>The static type of the argument decides: an exception does not use <c>Snap(object)</c> (design.md §5.6).</summary>
    [Test]
    [Arguments("Snap(Errors.Invalid)", true)]
    [Arguments("Snap(Errors.Derived)", true)]
    [Arguments("Snap(Errors.Nullable)", true)]
    [Arguments("Constrained(Errors.Invalid)", true)]
    [Arguments("Snap(Errors.Derived is null ? Errors.Invalid : new System.ArgumentException())", true)]
    [Arguments("Snap(Errors.Convertible)", true)]
    [Arguments("Snap((object)Errors.Invalid)", false)]
    [Arguments("Unconstrained(Errors.Invalid)", false)]
    public async Task Exception_UsesTheExceptionOverload(string call, bool exceptionOverload)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => {{call}};

                static Task Constrained<T>(T error) where T : System.Exception => Snap(error).WithName("error");

                static Task Unconstrained<T>(T value) => Snap(value).WithName("value");
            }

            {{Errors}}
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains(exceptionOverload ? "(global::System.Exception? arg0)" : "(object? arg0)");
    }

    [Test]
    public async Task ExceptionThatIsAlsoAStringCollection_IsAmbiguous()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap(Errors.Fragments);
            }

            {{Errors}}
            """);

        await Assert.That(result.CompilationErrors.Select(d => d.Id)).Contains("CS0121");
    }
}
