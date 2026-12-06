using Microsoft.CodeAnalysis;

namespace SnapIt.Generator.Tests;

/// <summary>
/// The synchronous and the asynchronous writer are overloads of one name. The generator tells them
/// apart by the parameters of the lambda, and SNAP012 finds an async lambda on the wrong one
/// (design.md §4, §5, §5.4).
/// </summary>
public class AsyncWriterTests
{
    private const string Text = "global::SnapIt.AsyncWholeSnap Snap0(global::Person arg0, global::SnapIt.AsyncSnapWriter<global::Person> arg1)";
    private const string Binary = "global::SnapIt.AsyncBinarySnap Snap0(global::Person arg0, global::SnapIt.AsyncSnapBinaryWriter<global::Person> arg1)";

    private static GeneratorHarness.Result Run(string members) => GeneratorHarness.Run($$"""
        using System.IO;

        public record Person(string Name);

        public class MyTest
        {
            {{members}}
        }
        """);

    [Test]
    [Arguments("Snap(new Person(\"a\"), (w, p, ct) => w.WriteAsync(p.Name))", Text)]
    [Arguments("Snap(new Person(\"a\"), async (w, p, ct) => { await w.WriteAsync(p.Name); })", Text)]
    [Arguments("Snap(new Person(\"a\"), WriteAsync)", Text)]
    [Arguments("Snap(new Person(\"a\"), delegate(TextWriter w, Person p, CancellationToken ct) { return w.WriteAsync(p.Name); })", Text)]
    [Arguments("SnapBinary(new Person(\"a\"), (s, p, ct) => s.WriteAsync(new byte[1], ct).AsTask())", Binary)]
    [Arguments("SnapBinary(new Person(\"a\"), async (s, p, ct) => await s.WriteAsync(new byte[1], ct))", Binary)]
    public async Task AsyncWriter_IsIntercepted(string snap, string signature)
    {
        GeneratorHarness.Result result = Run($$"""
            static Task WriteAsync(TextWriter w, Person p, CancellationToken ct) => w.WriteAsync(p.Name);

            [TUnit.Core.Test]
            public Task Method() => {{snap}};
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedCodeWarnings).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains(signature);
    }

    [Test]
    [Arguments("Snap(new Person(\"a\"), (w, p, ct) => Generated.WriteAsync(w, p, ct))", Text)]
    [Arguments("Snap(new Person(\"a\"), async (w, p, ct) => await Generated.WriteAsync(w, p, ct))", Text)]
    [Arguments("SnapBinary(new Person(\"a\"), (s, p, ct) => Generated.WriteAsync(s, p, ct))", Binary)]
    [Arguments("Snap(new Person(\"a\"), (w, p) => Generated.Write(w, p))",
        "global::SnapIt.WholeSnap Snap0(global::Person arg0, global::SnapIt.SnapWriter<global::Person> arg1)")]
    [Arguments("SnapBinary(new Person(\"a\"), delegate(System.Buffers.IBufferWriter<byte> w, Person p) { Generated.Write(w, p); })",
        "global::SnapIt.BinarySnap Snap0(global::Person arg0, global::SnapIt.SnapBinaryWriter<global::Person> arg1)")]
    public async Task WriterOverload_IsChosenByTheLambdaParameters_WhenTheLambdaUsesCodeFromAnotherGenerator(string snap, string signature)
    {
        GeneratorHarness.Result result = Run($$"""
            [TUnit.Core.Test]
            public Task Method() => {{snap}};
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains(signature);
    }

    [Test]
    [Arguments("Snap(new Person(\"a\"), Generated.Writer)")]         // Not a lambda, and its type is unknown
    [Arguments("SnapBinary(new Person(\"a\"), Generated.WriteAsync)")]
    [Arguments("Snap(new Person(\"a\"), w => Generated.Write(w))")]   // No writer has one parameter
    public async Task WriterThatCannotBeToldApart_ReportsSnap006(string snap)
    {
        GeneratorHarness.Result result = Run($$"""
            [TUnit.Core.Test]
            public Task Method() => {{snap}};
            """);

        await Assert.That(result.GeneratorDiagnostics.Select(d => d.Id)).IsEquivalentTo(["SNAP006"], CollectionOrdering.Matching);
        await Assert.That(result.GeneratorDiagnostics.Single().GetMessage()).Contains("or pass a writer as a lambda");
    }

    [Test]
    [Arguments("Snap(new Person(\"a\"), async (w, p) => await w.WriteAsync(p.Name))", "Snap")]
    [Arguments("Snap(new Person(\"a\"), async (w, p) => { await Task.Yield(); w.Write(p.Name); })", "Snap")]
    [Arguments("Snap(new Person(\"a\"), async delegate(TextWriter w, Person p) { await w.WriteAsync(p.Name); })", "Snap")]
    [Arguments("SnapBinary(new Person(\"a\"), async (w, p) => await Task.Yield())", "SnapBinary")]
    [Arguments("Snap(new Person(\"a\"), async (w, p) => await Generated.WriteAsync(w, p))", "Snap")]   // Also when it does not bind yet
    [Arguments("Snap(new Person(\"a\"), (w, p) => w.WriteAsync(p.Name))", "Snap")]   // Not async, but its task is thrown away
    [Arguments("Snap(new Person(\"a\"), (w, p) => WriteTaskAsync(w, p, default))", "Snap")]
    [Arguments("SnapBinary(new Person(\"a\"), (w, p) => new ValueTask<int>(1))", "SnapBinary")]
    [Arguments("Snap(new Person(\"a\"), WriteVoidAsync)", "Snap")]   // An async void method passed by name
    [Arguments("SnapBinary(new Person(\"a\"), WriteBytesVoidAsync)", "SnapBinary")]
    [Arguments("Snap(new Person(\"a\"), new SnapIt.SnapWriter<Person>(WriteVoidAsync))", "Snap")]
    public async Task AsyncLambdaOrAsyncVoidMethod_AsASynchronousWriter_ReportsSnap012(string snap, string entry)
    {
        GeneratorHarness.Result result = Run($$"""
            static async void WriteVoidAsync(TextWriter w, Person p) => await w.WriteAsync(p.Name);
            static async void WriteBytesVoidAsync(System.Buffers.IBufferWriter<byte> w, Person p) => await Task.Yield();
            static Task WriteTaskAsync(TextWriter w, Person p, CancellationToken ct) => w.WriteAsync(p.Name);

            [TUnit.Core.Test]
            public Task Method() => {{snap}};
            """);

        Diagnostic diagnostic = result.GeneratorDiagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("SNAP012");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        await Assert.That(diagnostic.GetMessage()).IsEqualTo(
            $"The writer of this {entry} call is async, but a writer with two parameters is the synchronous writer, so the snapshot is compared before the writer has finished. " +
            $"Add a CancellationToken parameter and return Task to use the asynchronous writer: {entry}(value, async (writer, v, cancellationToken) => ...).");
    }

    [Test]
    [Arguments("Snap(new Person(\"a\"), (w, p) => w.Write(p.Name))")]
    [Arguments("Snap(new Person(\"a\"), async (w, p, ct) => await w.WriteAsync(p.Name))")]
    [Arguments("SnapBinary(new Person(\"a\"), (w, p) => { })")]
    [Arguments("Snap(new Person(\"a\"), (w, p) => w.Write(p.Name.Length))")]   // An expression body that is not a task
    [Arguments("SnapJson(\"{}\", SnapIt.SnapJsonOptions.SortKeys)")]
    [Arguments("Snap(new Person(\"a\"), WriteNow)")]              // A synchronous method passed by name
    [Arguments("Snap(new Person(\"a\"), WriteTaskAsync)")]        // An async Task method with a token is the asynchronous writer
    public async Task OtherWriters_DoNotReportSnap012(string snap)
    {
        GeneratorHarness.Result result = Run($$"""
            static void WriteNow(TextWriter w, Person p) => w.Write(p.Name);
            static async Task WriteTaskAsync(TextWriter w, Person p, CancellationToken ct) => await w.WriteAsync(p.Name);

            [TUnit.Core.Test]
            public Task Method() => {{snap}};
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
    }
}
