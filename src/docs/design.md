# SnapIt Design

SnapIt is a C# snapshot testing library. It supports MSTest, TUnit, NUnit and xUnit v3, on Microsoft.Testing.Platform (MTP) and on VSTest, and is compatible with NativeAOT.

## 1. Platform and Scope

| Item | Decision |
| --- | --- |
| Library target frameworks | `net10.0;net11.0` |
| Test project target framework | `net10.0` only, so test runs never write the same snapshot file concurrently. `SnapIt.Tool.Tests` targets `net11.0`, like the tool (§11.5) |
| .NET SDK | 11.0.100 (pinned in `global.json`) |
| Test frameworks | MSTest ≥ 4.2, TUnit (stable), NUnit and xUnit v3 |
| Test platform | Microsoft.Testing.Platform (MTP) is what the tests of this repository run on: NUnit with NUnit3TestAdapter's MTP runner (`EnableNUnitRunner=true`), xUnit v3 as `xunit.v3.mtp-v2`. VSTest works too, because nothing in the core or in generated code uses the platform: argument values come from the test framework (§4). Checked by hand with MSTest 4.5.3, NUnit 5.0.0 and xUnit v3 (`xunit.v3.mtp-off`) on `dotnet test` in VSTest mode: a first run that fails, file names of parameterized tests, accepting with `SNAPIT_ACCEPT=1`, a matching run and a mismatch. It is not part of the automated tests. TUnit only runs on MTP |
| MTP extension | One command-line option, `--snapit-accept` (§8). The generator emits it into the test assembly, so the core does not reference the platform |
| NativeAOT | The core uses no reflection and sets `IsAotCompatible=true` |

## 2. Solution Layout

```text
src/SnapIt/                   Core runtime library
src/SnapIt/build/             SnapIt.targets, packed into build/ and buildTransitive/
src/SnapIt.Generator/         Source generator (netstandard2.0), packed into the SnapIt package under analyzers/dotnet/cs
src/SnapIt.Tool/              CLI tool `snapit` (dotnet tool, NativeAOT), see §11
test/SnapIt.Tests/            Core unit tests (TUnit)
test/SnapIt.Generator.Tests/  Generator tests (TUnit; generated output is snapshot-tested with SnapIt itself)
test/SnapIt.TUnit.IntegrationTests/   End-to-end tests that consume SnapIt the way a NuGet user does, with TUnit
test/SnapIt.MSTest.IntegrationTests/  Same, with MSTest
test/SnapIt.NUnit.IntegrationTests/   Same, with NUnit
test/SnapIt.XUnit.IntegrationTests/   Same, with xUnit v3
test/SnapIt.Tool.Tests/       CLI tool tests (TUnit)
test/SnapIt.AotSmoke/         NativeAOT smoke test (TUnit, PublishAot=true; publish with -r <RID> and run the exe)
```

- Users install **one package**, `SnapIt`. There are no per-framework adapter packages.
- The core does not depend on any test framework. Only generated code touches framework APIs.
- Parameterized tests need the argument values of the current test at run time. Generated code reads them **directly from the test framework's API** (the table in §4).
- Failing a test: the core throws an exception. Every framework treats it as a test failure.
- The `SnapIt.*.IntegrationTests` projects (one per framework) reference the generator as an analyzer and import `build/SnapIt.targets`, so they exercise the same path as a package consumer.

## 3. Entry Point

```csharp
return Snap(result);
```

- `Snap` is a static method on `SnapIt.Snapshot`.
- `build/SnapIt.targets` adds `<Using Include="SnapIt.Snapshot" Static="true" />` automatically. Set `SnapItImplicitUsings=false` to turn it off. This lives in a `.targets` file (not `.props`) because only then are properties set in the user's project file visible.
- `Snap()` returns a **lazy builder**. Methods on the chain only record settings. The comparison runs when the builder is **implicitly converted to `Task`**, so test methods do not need `async`. Builders also expose `GetAwaiter()`, so `await Snap(...)` works in async test methods.
  - Synchronous sources (`string`, spans, `ReadOnlySequence<byte>`, the JSON inputs other than `Stream`): the builder is a ref struct, uses synchronous IO, and returns a completed `Task`.
  - Asynchronous sources (`IAsyncEnumerable`, `Stream`, `TextReader`, `PipeReader`): the builder (`AsyncWholeSnap`, and `AsyncLineSnap` after `Split`) is a `readonly struct`, not a ref struct, and runs a real async flow. It wraps one reference to the recorded settings, so a builder step allocates only the new settings record. `default(AsyncWholeSnap)` has no settings and throws `InvalidOperationException` when used. It records every step (§6) and only reads the source when the snapshot runs. `.WithCancellation(ct)` cancels reading. After reading, the same whole/line mode logic as for synchronous sources runs, so the results are the same.
- `SnapBinary(...)` is the entry point for binary snapshots (§6.4). It follows the same rules: a lazy builder (`BinarySnap`, or `AsyncBinarySnap` for a `Stream`) that compares when it is converted to `Task` or awaited.
- If a `Snap()` call is not intercepted, its body throws `InvalidOperationException` explaining that the generator is not enabled.
- Because the builder is lazy, a builder that is never converted to `Task` or awaited never compares anything, and the test passes. SNAP009 (§4) reports the common forms of this mistake at compile time.

## 4. Source Generator

The generator uses **C# interceptors** to intercept every `Snap(...)`, `SnapLines(...)` and `SnapBinary(...)` call and bake the following into generated code at compile time:

- The class name, method name, and parameter names
- The snapshot directory, after applying `SnapItGlobalOptions` and `SnapItOptions`
- The project directory, read from the built-in `build_property.ProjectDir`

The interceptors live in the `SnapIt.Generated` namespace. `build/SnapIt.targets` appends it to `InterceptorsNamespaces`.

Argument **values** are only known at run time. Generated code reads them from the test framework (§2) and pairs them with the parameter names by index.

### Reading Argument Values

Each supported framework is described in the generator by its test attribute and a property path to the argument values (`src/SnapIt.Generator/TestFramework.cs`):

| Framework | Test attribute | Property path |
| --- | --- | --- |
| TUnit | `TUnit.Core.TestAttribute` | `TestContext.Current.Metadata.TestDetails.TestMethodArguments` |
| MSTest | `Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute` | `TestContext.Current.TestData` |
| NUnit | `NUnit.Framework.Interfaces.ISimpleTestBuilder` or `ITestBuilder` | `TestContext.CurrentContext.Test.Arguments` |
| xUnit v3 | `Xunit.v3.IFactAttribute` (also `Xunit.FactAttribute`, see below) | `(TestContext.Current.Test as IXunitTest).TestMethodArguments` |

- A test attribute matches when the attribute class, a base class, or one of its interfaces has the listed name. NUnit's `[Test]`, `[TestCase]`, `[TestCaseSource]`, `[Theory]` and `[Combinatorial]` share no base class, only the test builder interfaces.
- A path step may cast (`"Test as Xunit.v3.IXunitTest"` in `TestFramework.cs`). Generated code uses `as`, so a different runtime type gives `null` values instead of an exception.
- `Xunit.FactAttribute` also exists in xUnit v2, which has no `TestContext`. Matching it makes a parameterized xUnit v2 test report SNAP004 ("xUnit v3 is required") instead of a confusing SNAP001.

- A project that uses a framework's test attribute always references that framework, so generated code can call its API directly. No runtime registration is needed, which keeps it AOT-friendly.
- For parameterized tests, the generator checks that every property on the path exists in the referenced framework version (the first one static). If not, it reports SNAP004 with the required version instead of generating code that would not compile.
- Diagnostic IDs of `[Experimental]` properties on the path are read from the attribute and suppressed in generated code with `#pragma warning disable`. MSTest's `TestContext.Current` is one (`MSTESTEXP`, verified with MSTest 4.5.3).
- TUnit does not include an injected `CancellationToken` in the argument array. The runtime accepts arrays with or without it (§7.1).
- Tests without parameters do not touch the framework API, so they work with any version.
- Trade-off: generated code depends on the framework's API shape. If a framework renames these APIs, the generator must change with it. The SNAP004 check keeps such breaks readable.

The generator references `Microsoft.CodeAnalysis.CSharp` 5.0, so consumers need .NET SDK 10.0.100 or later. It also uses `PolyType.Roslyn`, a source-only package that is compiled into the generator, so nothing extra is packed.

### Recognizing Test Methods

- A method is a test method when one of its attributes matches the table above. This covers `[DataTestMethod]` (obsolete in MSTest 4, but it derives from `[TestMethod]`), `[TestCase]`, `[Theory]`, and custom attributes derived from them.
- A `Snap` call inside a lambda or local function belongs to the enclosing test method.

### Diagnostics

| ID | Severity | Condition |
| --- | --- | --- |
| SNAP001 | Error | `Snap` is called outside a test method and the chain has no `WithName`. With `WithName` (for example in a shared helper) the call is intercepted normally, using the enclosing class and member name as the default base name |
| SNAP002 | Warning | The snapshot value is a class/struct that does not override `ToString()`. The message suggests `SnapJson(value, jsonTypeInfo)` or a writer. Records, enums, tuples, anonymous types and BCL types override it. No warning when the static type is `object`, an interface, or a type parameter, because the runtime type is unknown |
| SNAP003 | Error | One test method (including its lambdas and local functions) contains more than one `Snap` call without `WithName` or `WithCaseName`. Reported on every such call after the first. The message suggests `.WithCaseName("...")`, which keeps the generated `{ClassName}.{MethodName}`, so renaming the class or method still renames the file |
| SNAP004 | Error | A parameterized test calls `Snap`, but the referenced test framework version does not have the API for reading argument values (for example MSTest before 4.2, or xUnit v2) |
| SNAP005 | Error | User code uses a type from the `SnapIt.Internal` namespace (reported by an analyzer; generated code is not checked) |
| SNAP006 | Error | A call to SnapIt's `Snap`/`SnapLines` cannot be resolved while the generator runs, so it would not be intercepted and would fail at run time. Two causes: another compile error in the call (the generator cannot tell this from the next cause, so the message names both), or an argument type that another source generator adds. Fix for the second: cast the argument, for example `Snap((object)value)`. The generic overloads (`SnapJson(value, jsonTypeInfo)` and the writers) are resolved by their shape instead (§5) |
| SNAP007 | Error | Two intercepted calls would use the same snapshot file: same snapshot directory and same compile-time name, ignoring case. Covers classes with the same name in different namespaces, overloads with the same parameter names, and equal constant `WithName`/`WithCaseName` values (after making them shell-safe). Unnamed calls in one method are left to SNAP003. Not checked when a non-constant `WithName`/`WithCaseName` decides the name |
| SNAP008 | Warning | A parameterized test has a parameter (or collection element) type that does not override `ToString()`, so every case would get the same file name. Not reported when the chain has `WithCaseName`. The message suggests overriding `ToString()` or building a case name from the parameters with `WithCaseName` |
| SNAP009 | Error | The result of a `Snap`/`SnapLines` chain is thrown away, so the comparison never runs and the test passes without checking anything (§3). Reported for an expression statement (`Snap(x);`, also in an async method without `await`), a `void` expression body (`void M() => Snap(x);`, `Action a = () => Snap(x);`), and a discard (`_ = Snap(x);`). Not reported when the result is stored and then never used (`Task t = Snap(x);` without `await`), which would need flow analysis |
| SNAP010 | Warning | A synchronous `Snap` gets a string collection whose static type is not exactly `IEnumerable<string>` (`string[]`, `List<string>`, `IReadOnlyList<string>`, ...). Its elements are joined without separators, which is rarely what `Snap(File.ReadAllLines(path))` means. The message suggests `SnapLines(...)`. To join on purpose, cast to `IEnumerable<string>` (`Snap((IEnumerable<string>)lines)`) or use `string.Concat`. Not reported when the static type is `IEnumerable<string>`, as for iterators and LINQ that stream tokens, nor for `ReadOnlyMemory` fragments |
| SNAP011 | Warning | A parameterized test (parameters other than `CancellationToken`) gives `WithCaseName` a compile-time constant, so every case gets the same file name. The message suggests building the name from the parameters, for example `WithCaseName($"after_{id}")`. Only checks whether the argument is constant; no flow analysis. The run-time registry (§8) also catches non-constant names that turn out equal |

- Every rule that names `Snap` also covers `SnapLines`, `SnapJson` and `SnapBinary`. The messages of SNAP001, SNAP003, SNAP006, SNAP007 and SNAP009 name the method that was called.
- SNAP002 and SNAP010 only check the one-argument `Snap(object?)` and `Snap(IEnumerable<string>)` overloads, so they never fire for a writer overload (§5.4, §6.4).
- A text snapshot, a JSON snapshot (`SnapJson`) and a binary snapshot with the same name count as the same snapshot, although their files differ in extension. This holds for SNAP003, SNAP007 and the run-time registry (§8). Use `WithCaseName` to keep both in one test. This keeps one rule: a name belongs to one snapshot.

### Generated-Code-Only APIs

Generated code lives in the user's assembly, so the APIs it calls must be public. All of them live in the `SnapIt.Internal` namespace (`SnapFactory`, `SnapshotTarget`, ...) and are marked `[EditorBrowsable(EditorBrowsableState.Never)]`. `[Experimental]` is not used: its meaning ("preview API, may change") is wrong here, and generated code would need `#pragma` to suppress it. SNAP005 enforces the rule at compile time instead.

Diagnostic rules are tracked in `AnalyzerReleases.Shipped.md` / `AnalyzerReleases.Unshipped.md` in the generator project.

## 5. Supported Inputs

| Input | Initial mode | Notes |
| --- | --- | --- |
| `string`, `ReadOnlySpan<char>` | Whole | |
| `ReadOnlySpan<byte>` | Whole | Decoded as UTF-8. A leading byte order mark is ignored |
| `ReadOnlySequence<byte>` | Whole | Same as `ReadOnlySpan<byte>`. Decoded in one call with `Encoding.UTF8.GetString(in ReadOnlySequence<byte>)`, so a character (or the byte order mark) may span two segments |
| `IEnumerable<string>` / `IAsyncEnumerable<string>` | Whole | Each element is a **fragment**, and the fragments are concatenated. SNAP010 warns when a synchronous call gets a concrete collection such as `string[]`, which usually holds lines (§4) |
| `IEnumerable` / `IAsyncEnumerable` of `ReadOnlyMemory<char>` or `ReadOnlyMemory<byte>` | Whole | Same as above. UTF-8 fragments use a stateful decoder, so a character may span two fragments |
| `SnapLines(IEnumerable<string>)` / `SnapLines(IAsyncEnumerable<string>)` | Line | Each element is one line, also an empty one and also the last one: `["a", ""]` is the line `a` and an empty line. An element is cut at every `\n` it contains and nothing is dropped, so `"a\nb"` is two lines and `"a\n"` is `a` and an empty line. To snapshot text that ends with a newline, use `Snap(text).Split()`, not `SnapLines(text.Split('\n'))`: the last element of that split is an empty string, which is a line. The asynchronous version reads all elements before comparing, like an asynchronous source with `Split()` |
| `Stream` | Whole | Read as UTF-8, asynchronously |
| `TextReader` | Whole | Read asynchronously |
| `PipeReader` | Whole | Read as UTF-8, asynchronously, the same way as `Stream` (§5.2) |
| Interpolated string: `Snap($"...")` | Whole | Formatted with `InvariantCulture` through `InvariantInterpolatedStringHandler` (§5.3) |
| class / struct / record: `Snap(object? value)` | Whole | Uses `ToString()` with `CultureInfo.CurrentCulture` set to `InvariantCulture` during the call (§5.3). `null` becomes the text `null`. SNAP002 warns when the type does not override `ToString()` |
| `Snap<T>(T value, SnapWriter<T> writer)` | Whole | The writer turns the value into text (§5.4) |
| Any byte input with an `Encoding`: `Snap(bytes, encoding)` | Whole | Decoded with that encoding instead of UTF-8 (§5.5) |

JSON inputs use `SnapJson` and are listed in §5.1. Binary inputs use `SnapBinary` and are listed in §6.4.

- `IEnumerable<ReadOnlySpan<...>>` is not supported. Iterators cannot yield ref structs (CS9267), so such sources are rarely practical. Use the `ReadOnlyMemory` versions instead.
- The `ToString()` overload takes `object?`, not a generic `T`. A generic `Snap<T>(T)` would win overload resolution for every argument (identity conversion), so a `List<string>` would print its type name instead of using the `IEnumerable<string>` overload.
- Synchronous sources are read into memory before comparing: whole mode needs the full content for `FromIndex`/`ToIndex`. Asynchronous sources are streamed chunk by chunk, unless `FromIndex`/`ToIndex`, `Replace`/`ScrubGuids` or `Split` need the full content (§6.1).
- Synchronous sources are read **when `Snap()` is called**, not when the snapshot runs. SnapIt enumerates an `IEnumerable`, calls `ToString()`, serializes JSON and decodes UTF-8 right away. Only the comparison is lazy (§3). `FromIndex`/`ToIndex` callbacks and `Replace` also run at once (so a `RegexMatchTimeoutException` comes from there). So the `Snap()` call itself throws an exception that happens while reading, such as an iterator that throws or invalid JSON. Asynchronous sources return it as a faulted `Task`. A test fails either way, and `Assert.ThrowsAsync(() => Snap(...))` catches both, because it runs the call inside the lambda.
  - `WholeSnap` is not lazy. It must stay a ref struct to hold span sources, and a lambda cannot capture a ref struct. A lazy version would need a separate field for each kind of source (`Func<string>`, `Utf8JsonReader`, `ReadOnlySpan<byte>`, ...). `From`/`To`/`FromIndex`/`ToIndex` would also have to change from running at once to being recorded. The only gain is the same exception timing as asynchronous sources. Speed and memory stay the same, because the content is read whole either way.
- `Stream` and `TextReader` sources are owned by the snapshot: they are disposed after reading, so `Snap(File.OpenRead(path))` needs no `using`. A `Stream` is read as UTF-8 unless it starts with a byte order mark of another encoding.
- Generators do not see each other's output. `MyContext.Default.Type` comes from the System.Text.Json source generator and does not exist while SnapIt's generator runs, so `SnapJson(value, MyContext.Default.Type)` does not bind yet. The same happens to a writer lambda whose body calls code that another generator adds. The generator then resolves the generic call itself, with `T` taken from the first argument. In the final compilation the call binds to the same method.
  - Each entry point has only one generic overload: `SnapJson<T>(T, JsonTypeInfo<T>, SnapJsonOptions)`, `Snap<T>(T, SnapWriter<T>)` and `SnapBinary<T>(T, SnapBinaryWriter<T>)`. So the method name and the number of arguments (two, or three with the options of `SnapJson`) are enough, and the type of the second argument is not needed.
  - This is one reason why JSON has its own method name. When `Snap` had both a `JsonTypeInfo<T>` and a `SnapWriter<T>` overload, the generator had to guess between them for an argument of an unknown type.
- `ReadOnlySequence<byte>` and `PipeReader` have their own overloads. Without them they would bind to `Snap(object?)`, which prints the type name. `System.IO.Pipelines` is part of the shared framework on `net10.0` and later, so SnapIt needs no extra package.

### 5.1 JSON (`SnapJson`)

`SnapJson` writes a value, or JSON that the test already has, as indented JSON. Every overload takes `SnapJsonOptions options = SnapJsonOptions.None` as its last parameter.

| Input | Builder | Notes |
| --- | --- | --- |
| `SnapJson<T>(T value, JsonTypeInfo<T>)` | `WholeSnap` | Serialized with `Utf8JsonWriter`. The indentation setting of the `JsonTypeInfo` is ignored. Non-ASCII text is kept as is unless the context sets its own encoder. NativeAOT-safe |
| `SnapJson(string)` | `WholeSnap` | The text must be one JSON value |
| `SnapJson(ReadOnlySpan<byte>)` | `WholeSnap` | UTF-8; also takes `byte[]`. Must be one JSON value. A leading byte order mark is skipped |
| `SnapJson(Utf8JsonReader)` | `WholeSnap` | One JSON value from the reader's position (below) |
| `SnapJson(Stream)` | `AsyncWholeSnap` | UTF-8, read asynchronously when the snapshot runs, then disposed. Must be one JSON value. A leading byte order mark is skipped |

- A separate method name, like `SnapLines` and `SnapBinary`:
  - `Snap(string)` and `Snap(Stream)` already mean "this text as it is", so "format this JSON text" cannot be an overload of `Snap`.
  - Before, the only way to format JSON bytes was `Snap(new Utf8JsonReader(bytes))`, which is hard to find, and a string had to be encoded first.
  - All JSON snapshots have one name, so the options and the file extension (§7.1) follow one rule.
  - `Snap<T>(T, X)` is left with one generic overload, the writer, so the generator does not have to tell `JsonTypeInfo<T>` and `SnapWriter<T>` apart (§5).
  - There is no alias on `Snap` for the value and reader overloads: one task has one spelling.
- There is no `SnapJson(object)`. It would need reflection-based serialization, which is not NativeAOT-safe. `SnapJson(order)` is a compile error, and the fix is to add the `JsonTypeInfo`.
- Output format, the same for every input: indented with 2 spaces, `\n` line endings on every OS (`JsonWriterOptions.NewLine`), `UnsafeRelaxedJsonEscaping`. The line ending is fixed because markers and index callbacks see the content before normalization (§6.1).
  - Property order is kept unless `SortKeys` is set. Duplicate keys are kept.
  - Numbers keep their original text (`1.0` stays `1.0`).
  - Strings are escaped again, so `"é"` in the input becomes `"é"`.
  - There are no options for indentation or escaping.
- `SnapJsonOptions` is a `[Flags]` enum with `None` and `SortKeys`.
  - It is an argument of the entry point, not a method on the builder. `WholeSnap` is shared by all text snapshots and does not know that its content is JSON, so `.SortKeys()` would need a separate `JsonSnap` type that repeats every method of `WholeSnap` and `AsyncWholeSnap`. With an argument, the entry point writes the final text at once and returns the builders that exist. `WholeSnap` does not have to be lazy for this (§5).
  - An enum, not a `bool`: `SnapJson(json, true)` does not say what it does, and a later option needs no new parameter. Adding an optional parameter to a public method is a binary breaking change.
  - `SortKeys` sorts the properties of every object by name, also in nested objects and in objects inside arrays. It is for content whose property order is not stable: the keys of a `Dictionary` or a `HashSet`, extension data, or the response of another service. Properties of a class are serialized in declaration order and do not need it.
    - The comparison is ordinal (`StringComparer.Ordinal`) on the unescaped name, so the result is the same under every culture and on every OS.
    - Array elements keep their order: the order of an array has a meaning in JSON.
    - Properties with the same name keep their relative order (the sort is stable).
    - The value overload serializes to a `JsonDocument` first (`JsonSerializer.SerializeToDocument`) and writes that sorted. Only calls with `SortKeys` pay for this second pass.
- Text, bytes and streams must be **one** JSON value: anything but white space after it throws `JsonException`. These inputs are a whole document, and a snapshot that silently drops the rest would hide a bug. Only the reader overload stops after one value, because a reader has a position inside a larger document.
- `SnapJson(Utf8JsonReader reader)` takes the reader **by value**. The snapshot reads a copy, so the caller's reader does not move. To snapshot part of a document and then keep reading, the caller keeps its own reader.
  - Which value is read follows `JsonDocument.ParseValue(ref reader)`:
    - `TokenType == None` (a new reader): the first value.
    - On `StartObject` / `StartArray`: the whole object or array.
    - On `PropertyName`: the value of that property.
    - On a primitive value: only that value.
  - Content after the value is neither read nor validated. Multiple top-level values (`AllowMultipleValues`, JSON Lines) are not supported.
  - A byte order mark is not skipped: the caller made the reader.
  - `Utf8JsonReader` is a ref struct, so it cannot live across `await`. Create it and call `SnapJson` in the same synchronous part of the method.
- `SnapJson(Stream)` reads the whole stream into a `JsonDocument` (`JsonDocument.ParseAsync`) when the snapshot runs, and then writes it as one chunk. JSON must be parsed whole, so memory is not bounded as it is for `Snap(Stream)`. `WithCancellation` passes its token to the parser. There is no overload with an `Encoding`: JSON input is UTF-8.
- Invalid or incomplete JSON (for example a reader with `isFinalBlock: false` that ends inside a value) throws the original `JsonException`, without wrapping. The error is in the input, not in the snapshot, and the original exception has the line and byte position. The synchronous inputs throw from the `SnapJson()` call, and a `Stream` throws when the snapshot runs, as every asynchronous source does (§5).
- The files are `*.expected.json` / `*.received.json` (§7.1).
- The synchronous inputs write into an `IBufferWriter<byte>` whose arrays come from `ArrayPool` (`PooledBufferWriter`), and the bytes are decoded to one string. Writing to a `MemoryStream` cost more than serializing. For 64K chars of JSON the step took 279 µs: serializing was 85 µs and decoding 34 µs. The rest was the stream growing and the writer copying into it.
- JSON DOM types (`JsonDocument`, `JsonElement`, `JsonNode`) have no overload yet. They can be added to `SnapJson` without changing how `Snap(object?)` binds. Until then: `SnapJson(element.GetRawText())` or `SnapJson(node.ToJsonString())`. `ReadOnlySequence<byte>`, `PipeReader` and `HttpContent` inputs can be added the same way.

### 5.2 `PipeReader`

- Read through `PipeReader.AsStream()`, so it shares the whole `Stream` path and gives the same results: byte order mark detection, chunked streaming, string-marker `From`/`To`, `Split()` and `WithCancellation`.
- The snapshot owns the reader, like a `Stream`: disposing the stream completes the `PipeReader` after reading, on failure, and when a `To` marker stops reading early.
- Cost: one extra byte copy into `StreamReader`'s buffer, plus one `PipeReader.ReadAsync`/`AdvanceTo` round trip per 1 KB buffer fill, compared with decoding `ReadResult.Buffer` directly. Reading the pipe directly was evaluated and rejected:
  - The copy runs at memory bandwidth (about 0.5–1 ms for 10 MB), and the round trips add about 1 ms for 10 MB. When this was evaluated the stream path spent about 90 ms on 10 MB, so it was 1–2%. That path now takes about 8 ms (§8), which makes it about 20% of a 10 MB snapshot, but still 1–2 ms. For a typical 1 KB snapshot it is tens of nanoseconds out of about 0.09 ms.
  - A direct reader would need its own read loop, cancellation, completion, and decoding across segments, for no noticeable gain.

### 5.3 Culture

Snapshot content must not depend on the culture of the machine that runs the test. So numbers and dates are formatted with `InvariantCulture`, as file names are (§7.1).

- `Snap(object? value)`: `CultureInfo.CurrentCulture` is set to `InvariantCulture` while `ToString()` runs, and restored afterwards. This also covers compiler-generated record `ToString()` and any nested `ToString()` call.
- `Snap($"...")`: `Snap(ref InvariantInterpolatedStringHandler handler)` takes the interpolated string before it becomes a `string`. The handler is an `[InterpolatedStringHandler] ref struct` that wraps `DefaultInterpolatedStringHandler` created with `InvariantCulture`, and forwards every `AppendLiteral`/`AppendFormatted` overload, so alignment and format strings (`{x,8:F2}`) work.
  - The format provider only reaches `IFormattable` values. Other values, such as records, are formatted with their own `ToString()`, which reads `CurrentCulture`. So every generic and `object` hole also runs with `CurrentCulture` set to `InvariantCulture`, the same way as `Snap(object?)`.
  - The handler is public, because the compiler builds it in the user's assembly, so it lives in the `SnapIt` namespace (not `SnapIt.Internal`) and is hidden with `[EditorBrowsable(Never)]`.
  - Callers write `Snap($"...")` without `ref`, as with `Debug.Assert(condition, $"...")`.
  - Overload resolution: a non-constant interpolated string binds to the handler overload. A constant interpolated string (all holes are constant strings) is a `string` constant and binds to `Snap(string)`, with the same result.
  - The generator keeps `ref`/`in`/`out` modifiers on interceptor parameters and arguments, so the interceptor signature matches.
- Not covered: text built before the call, such as `Snap(x.ToString())`, `Snap(string.Format(...))`, or a string variable holding an interpolated string. These use the culture at the place where they are built.

### 5.4 Custom Writers

For values that SnapIt cannot turn into text itself, for example a type that writes its own text format.

```csharp
public delegate void SnapWriter<in T>(TextWriter writer, T value);

Snap(order, (w, v) => v.WriteTo(w));
Snap(order, Writers.Order);   // a static field or method, to share one writer
```

- The writer is passed **on each call**, like `JsonTypeInfo<T>`. There is no registration by type and no global setting, because parallel tests could affect each other (§6.3). An explicit argument is NativeAOT-safe and does not change how `Snap(object?)` binds.
- It is a named delegate, like `IndexSelector` and `LinePredicate`, so a lambda, a method group and a static field all work. The parameter order `(writer, value)` follows `JsonSerializer.Serialize(writer, value)`.
- The writer runs **when `Snap()` is called**, like every synchronous source (§5). The result is a `WholeSnap`, so every whole-mode and line-mode operation is available. The `Snap()` call throws an exception from the writer as it is, without wrapping.
- Culture (§5.3): the `TextWriter` has `InvariantCulture` as its `FormatProvider`, and `CultureInfo.CurrentCulture` is set to `InvariantCulture` while the writer runs.
- Arguments: a `null` writer throws `ArgumentNullException` at once. A `null` value is passed to the writer as is. A writer that writes nothing gives an empty snapshot, which is valid.
- Not provided:
  - An asynchronous writer. Serialize to a `Stream` or `PipeReader` and snapshot that. SnapIt streams it with bounded memory. An asynchronous writer can be added without a breaking change.
  - `Func<T, string>`: it would be the same as `Snap(Convert(value))`.
  - A package for a serializer such as MessagePack or Protobuf. SnapIt stays one package without third-party dependencies (§2). Only the integration tests and the AOT smoke test use these two, as examples of binary snapshots (§6.4).

### 5.5 Encodings

Every byte input has a second overload that takes an `Encoding`, for content that is not UTF-8:

```csharp
Snap(File.OpenRead("legacy.txt"), Encoding.Latin1);
Snap(bytes, Encoding.Unicode);
```

- Inputs: `ReadOnlySpan<byte>`, `ReadOnlySequence<byte>`, `IEnumerable<ReadOnlyMemory<byte>>`, `IAsyncEnumerable<ReadOnlyMemory<byte>>`, `Stream` and `PipeReader`. Everything else about them (mode, ownership, streaming) is the same as without an encoding.
- Only the **input** is decoded with it. Snapshot files stay UTF-8 without BOM (§7.3): the CLI and git rely on one fixed encoding.
- Byte order marks: an explicit encoding is never replaced by what the content says. A leading BOM of that encoding (it decodes to U+FEFF) is skipped. The BOM of another encoding is not detected and is decoded like any other bytes. The overloads without an encoding keep their behaviour: a `Stream` or `PipeReader` still switches encoding on a BOM.
- Characters may span fragments or segments, as with UTF-8, because fragments pass through the encoding's stateful `Decoder`.
- Invalid bytes follow the encoding's own fallback (replacement characters by default). To fail instead, pass an encoding created with `throwOnInvalidBytes`.
- A `null` encoding throws `ArgumentNullException` at once.
- Code-page encodings (`Encoding.GetEncoding(1252)`) need `CodePagesEncodingProvider` registered by the test project, as everywhere in .NET.

## 6. Modes and Operations

A text builder has two states (binary snapshots have their own builders, §6.4). The type system limits which operations each state allows, so misuse fails at compile time:

```text
Snap(x)         → whole mode  WholeSnap / AsyncWholeSnap : .Split() / From/To (string) / FromIndex/ToIndex / Replace / ScrubGuids / With*
                                                           (async only) .WithCancellation
  .Split(...)   → line mode   LineSnap / AsyncLineSnap   : Include / Exclude / From/To (LinePredicate) / Replace / ScrubGuids / With*
```

All operations form a pipeline **in call order**. `From`/`To` always keep their markers (both ends inclusive) in both modes. Only `ToIndex` has an exclusive end, and its name says it works on an index.

### 6.1 Whole Mode

- String-marker `From("start")` / `To("end")`:
  - The markers are kept (both ends inclusive), as in line mode. Only the first match counts, and matching is ordinal.
  - Each call narrows the current content in call order and searches only what earlier calls kept. `.From("a").To("b")` finds the first `b` at or after the first `a`. `.From("a").From("b")` finds the first `b` after the first `a`.
  - Markers are matched against the content before line endings are normalized.
  - If a marker is not found, the snapshot fails with `SnapshotFilterException`.
  - An empty or `null` marker throws `ArgumentException` at once.
- `FromIndex(s => ...)` / `ToIndex(s => ...)`: for cases a string marker cannot express (`LastIndexOf`, the n-th match, a computed position).
  - `FromIndex`: the returned index is the start, **inclusive**. `ToIndex`: the returned index is the end, **exclusive**, like a C# `Range`.
  - The callback sees the content as narrowed by earlier calls, so `ToIndex` then `FromIndex` searches only the content before the `ToIndex` end.
  - The callback type is `IndexSelector` (`int (ReadOnlySpan<char> content)`), because `Func<ReadOnlySpan<char>, int>` is not usable before C# 13 and a named delegate documents the -1 convention.
  - If a callback returns -1, or an index outside `0..length`, the snapshot fails with `SnapshotFilterException`.
  - Why these are not overloads of `From`/`To`: an index-based `To(s => s.IndexOf("x") + "x".Length)` cuts the content without an error when the marker is missing, because `-1 + length` is a valid index. IntelliSense would also list both forms side by side with different end semantics. The string-marker form covers the common case and fails clearly.
- Synchronous sources: the whole content is already in memory, so `From`/`To`/`FromIndex`/`ToIndex` run immediately. A failure (marker not found, bad index) is reported when the snapshot runs, as a faulted `Task`, like every other failure. SnapIt skips later filters and writes no received file.
- Asynchronous sources:
  - Only string markers, no `FromIndex`/`ToIndex`, no `Replace`, no `Split`: **streamed** in chunks of 4096 chars (`IAsyncEnumerable` sources use each fragment as one chunk), so memory does not grow with the content. Each marker is a stage that remembers the last (marker length − 1) chars, so it finds a marker that spans chunks, even several short chunks. `To` stops reading the source once its marker is found. If a marker is not found, the received file is deleted.
  - With `FromIndex`/`ToIndex`, `Replace` or `Split`: the source is read whole, then all steps run in call order with the same in-memory implementation as synchronous sources. There is no ordering restriction between string markers, index filters and `Replace`. (`Replace` cannot stream: a match may span chunks.)
  - The two string-marker implementations (streamed and in memory) must give the same result. Equivalence tests check this, like `ComparisonPathsTests`.
  - The chunk size is not public. Text is always handled as chars. There is no byte-based `AsBytes()`: it would need a second, byte-based comparison path for little gain.
- `Include` and `Exclude` are not available in whole mode.
- There is no buffer-size setting and no separate chunk mode: string markers stream on their own, so nobody has to pick a size to get them. A setting can be added without a breaking change if someone needs it.

### 6.2 Line Mode (`Split`)

- `Split()`: splits on `\r\n`, `\n`, and `\r`.
- `Split(params ReadOnlySpan<string> separators)`: custom separators, for example `.Split("\r", "\r\n")`. At each position the earliest separator wins. When several start at the same position, the longest wins. At least one separator is required, and none may be empty or `null` (`ArgumentException`).
- A separator at the very end does not start an empty last line.
- Every kept line ends with `\n`, also the last one, as lines in a text file do. So a received file of line mode ends with a newline, and no kept line gives an empty file.
  - Why not join the lines with `\n` between them: the comparison ignores one final newline (§7.3), so an empty last line would not be compared. Lines `a` and an empty line would be `a\n`, the same as the single line `a`. Content `a\n\n` would match an expected file `a` with `Split()` but not without it. With a newline after every line, the two are `a\n\n` and `a\n`, and `Split()` alone never changes the result of a snapshot.
- `Exclude(l => ...)`: removes matching lines.
- `Include(l => ...)`: keeps only matching lines, the opposite of `Exclude`. When no line matches, the result is empty. That is not an error, as with an `Exclude` that removes every line.
- Line-based `From(l => ...)` / `To(l => ...)`:
  - The marker lines are included (both ends inclusive).
  - `From` only: takes everything to the end. `To` only: takes everything from the start.
  - Only the first matching block is taken.
  - If a marker is not found, the snapshot fails with `SnapshotFilterException` when it runs, and the partly written received file is deleted.
- Filters run **in call order**, and each filter only sees the lines that earlier filters kept. For example, `Exclude` before `From` can hide a marker line, and `Exclude` after `From`/`To` filters inside the block.
- Whole-mode `From`/`To`/`FromIndex`/`ToIndex` before `Split()` are applied first.
- Line mode has no string-marker `From`/`To` overload. "The line that contains `x`" is a different meaning from whole mode's "starting at `x`", and this design avoids one name with two meanings. `From(Line.Contains("x"))` says which meaning is used.
- Line predicates use the `LinePredicate` delegate: `bool (ReadOnlySpan<char> line)`.
  - `ReadOnlySpan<char>` has no `Contains(string)` overload in .NET, and SnapIt does not add one. In a lambda, use the existing APIs: `l.Contains("x", StringComparison.Ordinal)`, `l.StartsWith("x")`, `l.EndsWith("x")`, `l.IndexOf("x") >= 0`, or `l.SequenceEqual("x")`.
- The static class `Line` has ready-made predicates for the common cases, so most filters need no lambda:

  | Predicate | Matches a line that |
  | --- | --- |
  | `Line.Contains("x")` | contains `x` |
  | `Line.StartsWith("x")` / `Line.EndsWith("x")` | starts / ends with `x` |
  | `Line.Is("x")` | is exactly `x` (not named `Equals`, which would sit next to the static `object.Equals`) |
  | `Line.Matches(regex)` | has a match of the regex |
  | `Line.IsBlank` | is empty or only white space |

  - Text is compared ordinally. `Contains`/`StartsWith`/`EndsWith` reject an empty or `null` value with `ArgumentException`. `Is("")` matches an empty line. A `null` argument throws `ArgumentNullException`.
  - Each call returns a `LinePredicate`, so the builders need no new overloads. Other cases (ignoring case, combining conditions) stay lambdas. There is no `Not`/`And`/`Or`.
  - `Line` is in the `SnapIt` namespace, which is not imported automatically (only `SnapIt.Snapshot` is, as a static using, §3), so it needs `using SnapIt;`. The same holds for `Replacement` and the builder types.
- Processing is streamed and holds one line at a time. Reading stops as soon as a `To` marker is found.
- Each filter call returns a new builder, so a builder that is reused for two chains is not changed by either.
- `Replace` (§6.3) is a step of the same pipeline: it changes each line, and later filters see the changed line.

### 6.3 Replace (Scrubbing)

Masks volatile data such as IDs, dates and machine paths, so the snapshot stays stable. Available on all four text builders.

- `Replace(Regex regex, string replacement)`: same semantics as `Regex.Replace`, including `$1`, `${name}` and `$$` in the replacement.
  - It takes a `Regex`, not a pattern string, so `[GeneratedRegex]` and `RegexOptions` work, and the pattern is not parsed again on every call. `[GeneratedRegex]` on a partial property (C# 13) is recommended. A plain `Regex` also works under NativeAOT, where it falls back to the interpreter.
- `Replace(string oldValue, string newValue)`: plain text, ordinal.
- `Replace(Regex regex, MatchEvaluator evaluator)`: same semantics as `Regex.Replace(string, MatchEvaluator)`, for replacements that are computed from the match. The caller owns any state that the evaluator keeps. In line mode SnapIt calls it for the matches of every line, and a builder that runs twice calls it twice.
- `Replace(params ReadOnlySpan<Replacement> replacements)`: applies reusable replacements in order (see "Sharing scrubbers" below). The same as calling `Replace` once for each.
- `ScrubGuids()`: replaces GUIDs with numbered placeholders (see "Built-in scrubbers" below).
- Argument checks: a `null` `regex`, `replacement`, `newValue`, `evaluator` or `Replacement` throws `ArgumentNullException`. An empty or `null` `oldValue` throws `ArgumentException`. (`string.Replace` treats a `null` new value as empty, but SnapIt rejects `null` everywhere.)
- No match is not an error: content without a GUID is normal for a GUID scrubber. (Missing `From`/`To` markers fail because the output would be wrong.)
- Runs **in call order** with the other steps, and later steps see the replaced content. `.Replace(...).From("x")` searches the replaced content, and `.From("x").Replace(...)` only replaces inside what `From` kept.
- Whole mode:
  - Line endings are normalized to `\n` before matching, so `(?m)\d+$` and a plain `"a\nb"` also match CRLF content. A plain `oldValue` is normalized too, so `"a\r\nb"` matches as well. Snapshots are compared after normalization anyway (§7.3), so this changes no result. As a result, string markers after a `Replace` see `\n` only.
  - Matches may span lines. A whole-mode `Replace` before `Split()` is applied first.
  - Synchronous sources replace at once, like `From`/`To`. Asynchronous sources are read whole (§6.1).
- Line mode: applied to each line, so a match never spans lines. A replacement that contains `\n` is written as is, and the line is not split again.
- Exceptions from the regex (for example `RegexMatchTimeoutException`) are not wrapped. They follow the same timing as a `FromIndex` callback (§5).
- Sharing scrubbers: a `Replacement` holds one replacement and works on all four text builders. So a set of scrubbers is one `static readonly Replacement[]` that every test passes to `Replace` (example in the README).
  - The builders are different types (two of them ref structs), so one extension method cannot cover all of them. That is why `Replacement` exists. There is no global setting, because parallel tests could affect each other.
  - `Replacement` is a sealed class with one constructor per `Replace` overload (`(Regex, string)`, `(string, string)`, `(Regex, MatchEvaluator)`) and the same argument checks, which run when it is created. It is immutable and can be shared by tests that run in parallel.
  - A class, not a struct: it lives in `static readonly` fields, so allocation does not matter, and the built-in scrubbers are instances with their own behaviour.
  - On each builder a `Replacement` does exactly what the matching `Replace` overload does there (whole mode normalizes line endings first, line mode works line by line).
- Built-in scrubbers: `ScrubGuids()` on all four text builders, and `Replacement.Guids` for a shared array.
  - Each GUID becomes `Guid_1`, `Guid_2`, ... in order of first appearance. The same GUID always gets the same number (ignoring case), so the snapshot still shows that two places hold the same ID. The format follows Verify, and needs no quoting anywhere.
  - Only the hyphenated form is matched (`3f2a8c1e-...`, 8-4-4-4-12 hex digits), and only when it is not part of a longer run of letters or digits. An underscore may touch it (`id_3f2a8c1e-...`), which `\b` would not allow. The 32-digit form without hyphens is not matched: it cannot be told from a hash. Braces around a GUID stay.
  - Numbering starts again for each call and each run. It covers the whole content in whole mode and all lines in line mode. A builder that is reused does not continue the numbers of an earlier run. `Replacement.Guids` is one shared instance, and its numbering state is created per run.
  - Dates are not scrubbed: there are too many formats, and they depend on culture. Use `Replace(regex, "<date>")`.
- "Ignore whitespace" and similar comparison options are not separate flags. Use `Replace`.

### 6.4 Binary Mode (`SnapBinary`)

Compares bytes exactly, for example to check that a wire format does not change. Text snapshots of the same data stay possible with a `SnapWriter<T>` (§5.4) and are easier to review. Binary mode is for the bytes themselves.

| Input | Builder | Notes |
| --- | --- | --- |
| `SnapBinary(ReadOnlySpan<byte>)` | `BinarySnap` | Also takes `byte[]` |
| `SnapBinary(ReadOnlySequence<byte>)` | `BinarySnap` | |
| `SnapBinary<T>(T value, SnapBinaryWriter<T> writer)` | `BinarySnap` | The writer runs when `SnapBinary()` is called |
| `SnapBinary(Stream)` | `AsyncBinarySnap` | Read asynchronously when the snapshot runs, then disposed |

```csharp
public delegate void SnapBinaryWriter<in T>(IBufferWriter<byte> writer, T value);

SnapBinary(order, (w, v) => MessagePackSerializer.Serialize(w, v));   // MessagePack
SnapBinary(parcel, (w, v) => v.WriteTo(w));                           // Protobuf
```

- A separate method name is needed: `Snap(ReadOnlySpan<byte>)` and `Snap(Stream)` already mean UTF-8 text.
- `IBufferWriter<byte>` is what binary serializers write to (`MessagePackSerializer.Serialize`, Protobuf's `IMessage.WriteTo`, `Utf8JsonWriter`).
- The builders only have `WithName` and `WithCaseName` (and `WithCancellation` on `AsyncBinarySnap`). There is no `From`/`To`/`Split`/`Replace`: they work on text.
- Writer arguments follow §5.4: a `null` writer throws at once, a `null` value is passed on, and writing nothing gives a valid empty snapshot. Culture is not changed.
- Files are `*.expected.bin` / `*.received.bin` (§7.1), compared byte by byte without any normalization (§7.3).
- Git: a repository that normalizes line endings (`* text=auto`) decides by content if a file is text. So git can change the `\r\n` bytes of a `.bin` file that has no NUL bytes. Mark the files as binary in `.gitattributes`: `*.expected.bin binary`. The README says this, next to ignoring `*.received.txt`, `*.received.json` and `*.received.bin`.
- Not provided: `PipeReader` and `IAsyncEnumerable` inputs, an asynchronous writer, and a custom file extension (`WithExtension("msgpack")`). All can be added without a breaking change.

## 7. Snapshot Files

### 7.1 Naming

- Default format: `{ClassName}.{MethodName}@{param}={value}@{param}={value}...`
  - Accepted snapshot: `*.expected.txt`
  - Snapshot produced by this run: `*.received.txt`
  - JSON snapshots (`SnapJson`, §5.1) use `*.expected.json` and `*.received.json`, so editors and code review show them as JSON.
  - Binary snapshots (§6.4) use `*.expected.bin` and `*.received.bin`.
  - The entry point alone decides the extension: `Snap` and `SnapLines` give `.txt`, `SnapJson` gives `.json` and `SnapBinary` gives `.bin`. The steps after it do not change it. So `SnapJson(json).From("\"items\"")` or `.Split()` can leave content that is not valid JSON in a `.json` file. An editor may mark it, and the comparison works as usual.
  - The three extensions are fixed, because the CLI pairs received and expected files by them (§11). A name belongs to one snapshot whatever its extension (§4).
  - A tool that formats the JSON files of a repository (for example Prettier in a commit hook) can change an expected file. Line endings and a final newline do not matter (§7.3), but a short array put on one line is a mismatch. The README says to make such tools ignore `*.expected.json`.
- File names only use characters that need no quoting or escaping in PowerShell or bash: letters, digits, and `. _ - + = @`.
  - `@` separates the parameter part. It never appears in class, method, or parameter names, and in values it becomes `_`, so the parameter part can always be parsed.
  - Brackets, commas, parentheses, and spaces are avoided: `[` `]` are wildcards in both shells, and `,` splits arguments in PowerShell.
- Nested classes: `Outer.Inner.Method`
- Generic classes: type arguments are dropped.
- Inheritance: the name of the class that **declares** the test method is used.
- Argument value format:
  - Uses `IFormattable.ToString(null, InvariantCulture)`. `null` becomes `null`.
  - Arrays and collections are joined with `+` (for example `p1=1+2+3`).
  - Any character other than a letter, digit, or `. _ - + =` becomes `_`. Values longer than 50 chars are truncated.
  - Parameters of type `CancellationToken` are always excluded. The runtime accepts argument arrays with or without the excluded values.
- `WithCaseName(name)`: replaces the whole parameter part with `@{name}`. An empty string removes the parameter part.
  - It has two uses. One is a short name for a test case whose parameter values are long (cut at 50 chars) or do not format well. The other is a name for each of several snapshots in one test method (`.WithCaseName("after")`).
  - In a parameterized test, build the name from the parameters (`WithCaseName($"after_{id}")`), so each case keeps its own file. SNAP011 warns on a constant. The run-time registry (§8) catches equal names from different argument values.
- `WithName(name)`: replaces only the `{ClassName}.{MethodName}` part and keeps the parameter part. A blank name throws `ArgumentException`. Mainly for `Snap` outside a test method (SNAP001), for example in a shared helper.
- There is no separate "variant" method for several snapshots in one test: `WithCaseName` already covers it and keeps the generated `{ClassName}.{MethodName}`, which follows renames.
- Names given to `WithName` / `WithCaseName` follow the same shell-safe character rule (other characters become `_`), without the 50-char limit.
- Internally a target is `BaseName` + `Suffix`, so each method replaces only its own part, in any order.

| Test | File name |
| --- | --- |
| `MyTest.Basic()` | `MyTest.Basic.expected.txt` |
| `MyTest.WithArgs("value1")` | `MyTest.WithArgs@p1=value1.expected.txt` |
| `MyTest.Mixed(2.5, "a/b")` | `MyTest.Mixed@number=2.5@text=a_b.expected.txt` |
| `.WithCaseName("Name1")` | `MyTest.Method@Name1.expected.txt` |
| `.WithName("Shared.Helper")` | `Shared.Helper.expected.txt` |

### 7.2 Location

- Default: the directory of the test class source file.
- `[assembly: SnapItGlobalOptions(Directory = "...")]`: a relative path is based on the **project directory**, followed by the test class file's path relative to the project.
- `[SnapItOptions(Directory = "...")]`: a relative path is based on the **directory of the test class file**. Takes precedence over the global option. On a nested class, the nearest enclosing class with the attribute applies.
- Absolute paths are used as they are.
- If the global option is set but the project directory is unknown (`build_property.ProjectDir` missing, i.e. not an MSBuild build), the global option is ignored.
- The generator bakes the source directory, project directory, and option values into generated code. `SnapshotDirectory.Resolve` combines them at run time with `System.IO.Path`.
- Missing directories:
  - The **root** must exist: the test class file's directory (no option, or `SnapItOptions`) or the project directory (`SnapItGlobalOptions`). If it does not exist (for example, when only build output is run on another machine), SnapIt throws `SnapshotConfigurationException`. It tries no fallback location.
  - The snapshot directory below the root is **created** when it does not exist, so a new option works on the first run.

| Option | Test class file | Snapshot directory |
| --- | --- | --- |
| none | `<proj>/Features/OrderTests.cs` | `<proj>/Features/` |
| `[SnapItOptions(Directory = "Snapshots")]` | `<proj>/Features/OrderTests.cs` | `<proj>/Features/Snapshots/` |
| `[assembly: SnapItGlobalOptions(Directory = "Snapshots")]` | `<proj>/Features/OrderTests.cs` | `<proj>/Snapshots/Features/` |

### 7.3 Format

- Encoding: UTF-8 without BOM.
- Files are always written with `\n`. Both sides are normalized to `\n` before comparison.
- The final newline is ignored during comparison.
- Binary snapshots (§6.4) are written and compared as they are: no encoding, no newline handling, and a different length is a mismatch.

## 8. Comparison Flow

1. Run the pipeline and compare. There are two paths, with the same normalization, result, message and received file (`ComparisonPathsTests` checks this):
   - **In memory** (synchronous sources, and asynchronous sources that `Split`, `FromIndex`/`ToIndex` or `Replace`/`ScrubGuids` read whole): the content is already in memory. `ExpectedComparer` (below) compares it with the expected file block by block. The result is the same as normalizing both sides (§7.3), dropping one final `\n` from each and comparing them whole. **A match creates no file at all**. This path was measured when it was added, against writing the content to a temp file and comparing that (median per snapshot, Release, Windows). A match takes 1.0 → 0.3 ms for 1K chars, 8.7 → 2.5 ms for 1M and 75 → 28 ms for 10M. Most of the gain is the temp file: creating and deleting it cost about 0.5–0.7 ms (0.45 ms in the later measurement below). A mismatch takes about as long as before. The numbers under `ExpectedComparer` start from this result.
     - `ExpectedComparer` reads the expected file in blocks of 32K bytes (`File.OpenHandle`, `RandomAccess.Read`) into buffers from `ArrayPool`. So a match allocates almost nothing whatever the size of the content, and the expected file is never in memory as a whole.
       - A byte order mark selects the encoding (UTF-8, UTF-16 or UTF-32, as `StreamReader` detects them). Without one the file is UTF-8. Each block is decoded with the encoding's stateful `Decoder`, so a character may span two blocks.
       - Each side is cut into runs that contain no `\r` (found with the vectorized `IndexOf`). A `\r\n` or `\r` between runs counts as one `\n`, also when it spans two blocks. Runs are compared with `CommonPrefixLength`. Content without `\r` is one run and is never copied.
       - The final newline: on each side a `\n` is held back until more text follows it, so the last one is never compared.
       - The comparer only counts the chars that matched. The line and column of the first difference are worked out from the content on a mismatch, so a match does not pay for them.
       - Content is pushed in with `Append`, which may be called more than once. The result is the same however the content is cut.
       - Measured against reading the expected file with `File.ReadAllText` and comparing whole strings, together with the fewer file system calls below (median per matching snapshot, Release, Windows, warmed up): 0.29 → 0.085 ms for 1K chars, 0.41 → 0.12 ms for 64K, 2.3 → 0.39 ms for 1M and 28 → 5.1 ms for 10M. With CRLF content, 10M took 38 → 6.6 ms. Allocation went from about 2–4 times the content to about 1 KB at every size.
     - Line mode does not join the kept lines in memory. Each kept line, and the `\n` that ends it (§6.2), is pushed through the streamed comparison below as the pipeline produces it. A match creates no file and keeps nothing. On a mismatch the received file is started from the expected file, and the pipeline continues from where it is. So the user's predicates and evaluators run once for each line. Measured for `Split()` on 10M chars: 49 → 13 ms, and 78 MB → about 1 KB allocated.
     - `SnapLines(IEnumerable<string>)` copies its elements into an array when it is called (the references, not the text), and line mode reads the lines from that array. The caller's sequence is still enumerated at the call, so its iterator runs there and its exceptions surface there. The text itself is not copied. `SnapLines(IAsyncEnumerable<string>)` collects its elements into the same kind of array when the snapshot runs, so both versions give the same lines (§5). The elements are not joined and split again: that would drop an empty last element, and `["a", ""]` would pass where `["a"]` is expected.
   - **Streamed** (asynchronous sources otherwise, §6.1): each chunk is pushed into the same `ExpectedComparer` as it arrives and then forgotten, so memory stays bounded. **A match creates no file here either.**
     - The input may be enumerable only once, so it cannot be produced again to write the received file. It does not need to be: up to the first difference, the content **is** the start of the expected file. At the first difference the received file is started with three parts:
       1. The first N normalized chars of the expected file, read again from the beginning. N is the number of chars that matched before the current chunk.
       2. A newline that was held back.
       3. The current chunk and everything after it.
     - The line and column of the first difference are counted while that start is written, so a match does not pay for them.
     - Without an expected file there is nothing to compare with, and all content goes to the received file from the first chunk.
     - Measured against writing every chunk to a temp file and comparing char by char (median per matching snapshot, Release, Windows, warmed up, `Snap(Stream)`): 1.0 → 0.095 ms for 1K chars, 1.8 → 0.12 ms for 64K, 9.0 → 0.7 ms for 1M and 80 → 8 ms for 10M. Creating, writing and deleting a temp file alone cost about 0.45 ms. Chunks larger than 4096 chars were measured and made no difference.
   - The received content is written to a unique temp file in the test output directory (`{AppContext.BaseDirectory}/snapit/{guid}.tmp`), only on a mismatch or when there is no expected file. So tests that run at the same time never share an open file. TUnit runs tests in parallel by default, and a multi-targeted test project runs one process per target framework. A killed test process leaves nothing next to the source code, and `dotnet clean` removes leftovers. When the output and the snapshots are on different volumes, the move becomes a copy and delete, which still works.
2. Result:
   - No expected file: move the temp file to the received file, replacing it, and throw `SnapshotMismatchException`. The move is retried briefly when another run replaces the file at the same moment.
   - Content differs: the same.
   - Content matches: delete any received file left by an earlier run. The test passes. No temp file exists.
   - File system calls are the whole cost of a small matching snapshot (about 35–80 µs each on Windows, against a few µs for the comparison), so a match makes as few as possible:
     - The root directory is checked once per run, not once per snapshot.
     - The snapshot directory is only created when a received file is written. A match needs no directory: the expected file was just read from it.
     - The expected file is opened without asking first if it exists. A missing file shows as a failed open (`FileNotFoundException` or `DirectoryNotFoundException`, caught inside SnapIt). That only happens on the path that fails with `SnapshotMismatchException` anyway.
     - Received files left by an earlier run are listed once per snapshot directory, on its first snapshot. Later, a received file is only deleted when it is in that list or was written by this run. Another process can write a received file into the directory during the run, for example another target framework of the same test project. A match in this process does not delete that file, because it belongs to the result of the other process.
   - A line-mode filter error or an exception while reading deletes the temp file and any older received file. A whole-mode filter error on content that is in memory fails before any file is touched. A string marker that is not found in a streamed source does the same as a line-mode error (§6.1).
   - Binary snapshots (§6.4) use the same two paths and the same results, on bytes, without `ExpectedComparer` (there is nothing to decode or normalize). The expected file is read in blocks of 64K bytes into a pooled buffer (`File.OpenHandle`, `RandomAccess.Read`) and each block is compared with `CommonPrefixLength`. A match creates no file and allocates nothing that grows with the content, on both paths. A `Stream` starts its received file at the first difference, as the streamed text path does. The bytes that matched are copied from the start of the expected file, and the rest of the stream follows. Equivalence tests check that both paths give the same result, message and received file.
3. Accepting a snapshot: run `snapit accept` (§11), rename the received file to expected by hand, or let the test run accept it (below).

### Accepting During the Test Run

A test run can accept every snapshot that differs or has no expected file, in one step:

| Switch | How |
| --- | --- |
| `--snapit-accept` | An option of the test application: `dotnet test --snapit-accept`, or `MyTests.exe --snapit-accept` |
| `SNAPIT_ACCEPT` | An environment variable with the value `1` or `true` (ignoring case) |

- With the switch on, a snapshot that would fail writes its content to the expected file instead of the received file, deletes an older received file, and the test **passes**. The file has the same content that the received file would have. Review the change with `git diff` afterwards.
- Nothing else changes: a snapshot that matches does the same as without the switch, and a filter error (§6) still fails.
- On a CI server the switch is ignored, and the failure message says so. A run that accepts everything can never fail, which is never wanted there. A CI server is recognized by the environment variable `CI` or `TF_BUILD` with the value `1` or `true`.
- There is no per-call switch (`.AutoAccept()`): it is easy to commit by mistake.
- The option does not make the core depend on Microsoft.Testing.Platform. The generator emits the extension into the test assembly, which references the platform anyway, the same way as it reads test arguments from the test framework (§4):
  - `SnapIt.Generated.SnapItTestingPlatformBuilderHook` registers an `ICommandLineOptionsProvider` for `--snapit-accept`. Without it the platform rejects the option.
  - The provider calls `SnapshotAcceptance.Enable()` in the core from `ValidateCommandLineOptionsAsync`, when `IsOptionSet("snapit-accept")` is true. The platform calls that method with the parsed options before any test runs, so an option in a response file (`MyTests.exe @args.rsp`) works too. The raw argument array of the hook is not used: it only holds `@args.rsp`.
  - `build/SnapIt.targets` adds a `TestingPlatformBuilderHook` item with that type name. The platform's MSBuild task then calls the hook from the `SelfRegisteredExtensions` class it generates into the test assembly. TUnit, MSTest, NUnit and xUnit v3 all call that class from their entry points.
  - The generator only emits the hook when the compilation references Microsoft.Testing.Platform. Set `SnapItTestingPlatformExtension=false` to leave out the MSBuild item, for a project with its own entry point that does not call `SelfRegisteredExtensions`.
  - xUnit v3: `dotnet test --snapit-accept` works, because it starts the test application on the platform. Running the test executable directly starts xUnit's own console runner unless the project sets `UseMicrosoftTestingPlatformRunner`; that runner knows no platform options and rejects `--snapit-accept`. `SNAPIT_ACCEPT` works either way.
- Verified with the four integration test projects and the NativeAOT smoke test: with an expected file deleted, the run with `--snapit-accept`, given directly or in a response file, passes and writes the file again (for xUnit through `dotnet test`, and also with `SNAPIT_ACCEPT=1`). The file is the received file that the run would have written, so a line-mode snapshot ends with a newline (§6.2) even when the file it replaces did not.
- Overwriting the expected file needs it closed first: the in-memory paths dispose their reader of the expected file before they accept, because Windows does not replace a file that is open.

### Measurements

The numbers in this document come from a small console program that is not in the repository. This section records how it measured and its last complete run, so later numbers can be compared with them.

- Method:
  - Release build, `net10.0`, Windows 11, local SSD. The program called `SnapFactory` directly, without the generator.
  - Each case ran 3 times to warm up. The result is the median of 300 runs up to 64K chars, 30 runs for 1M and 8 for 10M. Allocation is the difference of `GC.GetTotalAllocatedBytes` divided by the number of runs.
  - The content is repeated English lines with `\n`. The expected file is UTF-8 without BOM.
  - "Before" and "after" were built from two copies of the source and run in turn, twice. The tables report the second round.
- Last complete run (2026-12-05). "Before" is commit `ba90bed`: the in-memory path already existed, the expected file was read with `File.ReadAllText`, and streamed sources wrote every chunk to a temp file. Median ms per snapshot, before → after:

  | Case | 1K | 64K | 1M | 10M | Allocated for 10M |
  | --- | --- | --- | --- | --- | --- |
  | `Snap(string)`, match | 0.296 → 0.084 | 0.435 → 0.118 | 2.47 → 0.42 | 34.6 → 5.15 | 39 MB → 1 KB |
  | `Snap(string)` with CRLF, match | 0.286 → 0.088 | 0.449 → 0.306 | 3.24 → 0.67 | 36.9 → 7.55 | 77 MB → 1 KB |
  | `Split()`, match | 0.295 → 0.087 | 0.501 → 0.414 | 3.50 → 1.12 | 51.4 → 12.6 | 78 MB → 1 KB |
  | `Split()` with CRLF, match | 0.302 → 0.091 | 0.483 → 0.432 | 2.87 → 1.28 | 48.7 → 13.4 | 77 MB → 1 KB |
  | `SnapLines`, match | 0.290 → 0.088 | 0.414 → 0.318 | 3.21 → 0.98 | 49.4 → 10.0 | 98 MB → 1.3 MB |
  | `SnapJson(value, JsonTypeInfo)`, match | 0.307 → 0.097 | 0.785 → 0.747 | 5.83 → 4.60 | 62.0 → 35.4 | 151 MB → 22 MB |
  | `Snap(TextReader)`, match | 1.000 → 0.089 | 1.660 → 0.125 | 9.75 → 0.44 | 89.8 → 5.08 | 19 KB → 2 KB |
  | `Snap(Stream)`, match | 0.989 → 0.090 | 1.601 → 0.121 | 9.71 → 0.48 | 86.8 → 5.36 | 22 KB → 5 KB |
  | `SnapBinary(span)`, match | 0.272 → 0.079 | 0.276 → 0.084 | 0.49 → 0.22 | 3.68 → 2.35 | 9.8 MB → 1 KB |
  | `SnapBinary(Stream)`, match | 0.942 → 0.078 | 1.220 → 0.087 | 3.62 → 0.25 | 27.5 → 2.70 | 10 KB → 1 KB |
  | `Snap(string)`, mismatch | 1.864 → 1.713 | 2.340 → 2.207 | 7.24 → 6.38 | 58.9 → 41.9 | 39 MB → 16 KB |
  | `Snap(Stream)`, mismatch | 1.759 → 1.667 | 2.467 → 2.203 | 10.39 → 5.30 | 86.5 → 34.9 | 27 KB → 20 KB |

  - A mismatch still writes a temp file and moves it, so a small mismatch is no faster. Large ones are faster because the expected file is no longer read whole.
  - 1000 different snapshots of 1K in one directory, each run once, took the same time per snapshot as one snapshot run repeatedly (measured on `ba90bed`).
- File system calls (median µs, a 1K file, on `ba90bed`). The first five together are 259 µs, which was the whole 0.286 ms of a small matching snapshot at that time:

  | Call | µs |
  | --- | --- |
  | `Directory.Exists(root)` | 48 |
  | `Directory.CreateDirectory`, already there | 48 |
  | `File.Exists`, the file is there | 50 |
  | `File.ReadAllText`, 1K | 79 |
  | `File.Delete`, no such file | 34 |
  | `File.OpenHandle` + `GetLength` + `Read` + `Dispose`, 1K | 75 |
  | `Directory.GetFiles("*.received.*")` | 68 |
  | Temp file: create, write, delete | 450 |
  | `Path.GetFullPath` + `Path.Combine` | 0.3 |

  What remains of a small match, about 0.08 ms, is almost all the 75 µs of opening and reading the expected file.
- JSON input (§5.1), median per call, same process, warmed up:

  | Size | `MemoryStream` + `GetString` | `PooledBufferWriter` + `GetString` | Serializing only | `GetString` only |
  | --- | --- | --- | --- | --- |
  | 1K | 4.4 µs (7.8 KB) | 3.8 µs (2.1 KB) | 3.3 µs | 0.1 µs |
  | 64K | 283 µs (441 KB) | 128 µs (136 KB) | 88 µs | 35 µs |
  | 1M | 2,568 µs (7,422 KB) | 1,812 µs (2,158 KB) | 1,430 µs | 212 µs |

- Line mode costs more than whole mode (12.6 against 5.15 ms for 10M) because each line is split, filtered and written twice. That is about 170,000 lines at about 50 ns each.
- How far the numbers can be trusted:
  - Three warm-up runs are not enough for cases that loop over every line or element (CRLF content, `Split()`, `SnapLines`, JSON). At 64K–1M they measure code that the runtime is still tiering up, which is why their 64K column is out of line with 1K and 1M. With `DOTNET_TieredCompilation=0`, `Snap(string)` with CRLF took 0.127 ms for 64K. Real tests also run code that is not warmed up, so the numbers are not wrong. But do not compare absolute values from different runs.
  - Large allocations of one case (the large object heap) disturb the cases that run after it in the same process. Compare "before" and "after" only when both ran under the same conditions and in the same order.
  - Only measured on Windows. File system calls usually cost much less on Linux and macOS, so the gain from making fewer of them is smaller there.
  - Before any further performance work, use a larger warm-up or BenchmarkDotNet.
- Measured and left as it is, because it made no difference: stream chunks of 32K instead of 4096 chars. 10M took 8.1–9.1 ms both ways, because the time is in the comparison.

### Snapshots That Share a File

Two snapshots that end up with the same file overwrite each other. They are found as early as possible:

| When | Check | Finds |
| --- | --- | --- |
| Compile time | SNAP003 | Several unnamed `Snap` calls in one test method |
| Compile time | SNAP007 | Calls with the same directory and compile-time name (same class name in other namespaces, overloads, equal constant names, names that differ only in case) |
| Compile time | SNAP008 | Parameter types whose values all format as the type name |
| Run time | Name registry | Different raw names that give the same file: characters replaced with `_` (`"a b"` and `"a/b"`), values cut at 50 chars, or names that differ only in case |

- The run-time registry maps each snapshot file (case-insensitive, on every OS) to its **raw name**: the name before characters were replaced and values were cut. A second snapshot with the same file but a different raw name throws `SnapshotConfigurationException`, suggesting `WithCaseName`/`WithName`.
- With `WithCaseName`, the raw name also contains the **original parameter part** next to the case name: the argument values before cutting and replacing. So two cases with different argument values but the same case name throw, even when the name is not a constant. (SNAP011 only catches constants.)
- The registry only lives in memory for one run and does not compare with earlier runs. If an argument value changes and the case name stays, that is not an error. The snapshot is compared with the existing expected file as usual.
- The check is deterministic: the result is the same if the two tests run at the same time or not.
- Running the same snapshot again (a TUnit retry or repeat, or two identical argument rows) has the same raw name and is not an error. This is why the registry compares names, not "the current test": TUnit retries reuse the test context.
- Not found: `Snap` in a loop without names, two non-constant `WithName` values that are equal, and parameter values whose own `ToString()` returns the same text. The last one includes a non-constant `WithCaseName` that gives the same name to cases whose parameter types do not override `ToString()` (SNAP008). Their original parameter parts are all the type name, so the raw names match. These compare against the same expected file: different content fails as a mismatch, and the same content does no harm.

## 9. Exception Hierarchy

```text
SnapItException                    C# 15 closed class
├─ SnapshotMismatchException       content differs / expected file missing
├─ SnapshotFilterException         From/To marker not found, or index is -1
└─ SnapshotConfigurationException  snapshot directory not found, test argument values missing, etc.
```

`SnapItException` uses the C# 15 `closed` modifier: only SnapIt can derive from it, and a `switch` over its three direct descendants is exhaustive without a default arm. The compiler needs `System.Runtime.CompilerServices.IsClosedTypeAttribute`, which ships in the .NET 11 runtime. For the `net10.0` build, [PolySharp](https://github.com/Sergio0694/PolySharp) generates it as an internal polyfill (a private, build-time-only dependency).

The failure message includes:

- The full paths of the received and expected files
- The first difference: line and column. The message shows only the first one, and `snapit diff` shows the rest (§11)
- Without an expected file, the first line is `Snapshot expected file not found: <name>`, and there is no line for a first difference
- A final hint line, so users and AI agents know the next step:
  - On a mismatch: ``Run `snapit diff "<received path>"` to see the full diff.``
  - Without an expected file: ``Run `snapit diff "<received path>"` to see the content, and `snapit accept "<received path>"` to accept it.``

A `SnapshotFilterException` has the same shape, with the snapshot name first and the step that failed on the second line:

```text
Snapshot filter failed: MyTest.Method
  From: the marker "x" was not found
```

For a binary snapshot (§6.4) the first difference is a byte offset in hexadecimal instead of a line and column. The message also gives the length of both sides:

```text
Snapshot mismatch: MyTest.Wire
  expected: <path>.expected.bin (128 bytes)
  received: <path>.received.bin (131 bytes)
  first difference at offset 0x2A
Run `snapit diff "<path>.received.bin"` to see the full diff.
```

## 10. Examples

Usage examples are in the [README](../../README.md). The `SnapIt.*.IntegrationTests` projects have one working test for each feature.

## 11. CLI Tool: SnapIt.Tool

Reads `*.received.txt` and `*.expected.txt` (and the `.json` files of `SnapJson` and the `.bin` files of binary snapshots) and shows the differences to users or AI agents. JSON snapshots are text: they are found, diffed and accepted the same way as `.txt` files.

### 11.1 Commands

| Command | Description |
| --- | --- |
| `snapit diff [--filter <pattern>] [path...]` | Shows the differences |
| `snapit accept [--filter <pattern>] [path...]` | Renames received files to expected, overwriting the existing expected files |

- Each `path` can be a directory or a single file (received or expected). Without a path, the current directory is used.
- Several paths give the snapshots of all of them. A snapshot that two paths both reach is handled once (paths are compared ignoring case, as the run-time registry does, §8). This is also how a glob works in bash: the shell turns `*.received.txt` into several paths.
- `--filter <pattern>` keeps the snapshots whose name matches the pattern. It is the way to select by name in PowerShell, which does not expand a glob for a program.
  - The name is the file name without `.received.txt`, `.received.json` or `.received.bin`, for example `OrderTests.Discount@level=gold`.
  - `*` matches any number of characters and `?` matches one. The pattern must match the whole name, ignoring case: `OrderTests` matches nothing, `OrderTests.*` matches every snapshot of the class.
  - It applies to every path, also to a single file. The option may come before or after the paths, and only once.
  - Matching uses `FileSystemName.MatchesSimpleExpression` from the BCL. There is no `**`: a directory is already searched recursively, and a full glob would need another package.
- For a directory, the tool finds `*.received.txt` files recursively, except in `bin/` and `obj/`, and pairs each with `*.expected.txt` by file name prefix. It handles the files in the order of their paths (ordinal).
- For a single file, the name says which snapshot is meant. The file itself does not have to exist. So `snapit diff "<received path>"` from a failure message (§9) still works after the test passed and the received file is gone. It then reports that there are no received files. A path that is not a directory and does not end in `.received` or `.expected` followed by `.txt`, `.json` or `.bin` is a usage error.
- No received files: prints `No received files found.`
- `accept` prints `accepted: <expected path>` for each file.
- `--help` or `-h` anywhere on the command line prints the usage and exits with 0. No command, an unknown command, an unknown option (anything else that starts with `-`), `--filter` without a pattern or `--filter` twice is a usage error.
- The tool parses command-line arguments by hand. Switch to System.CommandLine when options grow.
- All logic is in `App.Run(args, output, error, color, currentDirectory)`, which touches no console and no process state, so the tests call it directly.

### 11.2 Diff Output

- Format: git-style unified diff with 3 lines of context. Each file starts with a header with the full paths, and an empty line separates the files:

  ```text
  --- expected: <path>.expected.txt
  +++ received: <path>.received.txt
  @@ -1,3 +1,3 @@
   a
  -b
  +x
   c
  ```

- Color: used when writing to a terminal. Disabled when output is redirected to a file or pipe, or when `NO_COLOR` is set to a non-empty value. The header is bold, `@@` lines are cyan, removed lines red and added lines green.
- Output is written as UTF-8.
- Comparison semantics match the core (§7.3): newlines are normalized to `\n` and the final newline is ignored.
- No expected file: the whole received file is shown as added lines, and the expected line of the header ends with `(new snapshot)`.
- Received and expected are the same: `identical` follows the header.
- No character-level highlighting within a line.
- Binary snapshots (`*.received.bin` / `*.expected.bin`, §6.4) are found, paired and accepted the same way. `snapit diff` shows the length of both files and a hex dump from each side. The dump has the 16-byte row with the first different offset and the rows before and after it. It is not a full binary diff. A side that has no bytes shows `(empty)`. A new binary snapshot shows only the header.

  ```text
  --- expected: <path>.expected.bin (40 bytes)
  +++ received: <path>.received.bin (40 bytes)
  first difference at offset 0x12
  expected:
    00000000  00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F  |................|
    00000010  10 11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F  |................|
    00000020  20 21 22 23 24 25 26 27                          | !"#$%&'|
  received:
    00000000  00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F  |................|
    00000010  10 11 FF 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F  |................|
    00000020  20 21 22 23 24 25 26 27                          | !"#$%&'|
  ```

### 11.3 Exit Codes

| Code | Meaning |
| --- | --- |
| `0` | `diff`: no differences, or no received files found. `accept`: done, also when there was nothing to accept |
| `1` | `diff`: differences found (including new snapshots) |
| `2` | Usage error or IO error. The message goes to standard error |

### 11.4 Diff Algorithm

- A line-based Myers diff, implemented in the core `SnapIt` library. No external dependencies, and AOT-safe.
- The diff types are `internal`, so the `SnapIt` package gets no public types that have nothing to do with writing tests. The tool does not reference the core project. It compiles the source files it needs (`LineDiff.cs`, `UnifiedDiff.cs`, `LineSplitter.cs`) into itself with `<Compile Include="..." />`. So the core needs no `InternalsVisibleTo`, and the tool ships no `SnapIt.dll`.
- Two parts:
  - `LineDiff.Compute(expected, received)` gives the list of lines, each marked same, removed or added.
    - Lines are split the way line mode splits them: on `\r\n`, `\n` and `\r`, and a newline at the very end starts no line. So the result follows §7.3. Content that is one empty line counts as no lines, because `""` and `"\n"` are equal in §7.3.
    - Lines that are equal at the start and at the end are set aside first, and Myers only runs on the part between them. A snapshot usually differs in a few lines, so this keeps large files cheap.
    - It is the basic O(ND) algorithm, and it keeps the state of every round to walk back. Memory grows with the square of the number of differences. The linear-space variant is not needed yet.
    - In a run of changed lines, removed lines come before added lines, as in git.
  - `UnifiedDiff.Format(lines, context)` gives the hunks, one output line at a time: `@@ -start,count +start,count @@`, then lines that start with a space, `-` or `+`.
    - Changes with at most `2 × context` equal lines between them share a hunk.
    - Both counts are always written, also when they are 1. A side with count 0 gives the line before the hunk as its start (0 at the top of the file), as GNU diff does.
    - No file header, no `identical` and no color: those belong to the tool (§11.2). Every line starts with `@`, a space, `-` or `+`, so the tool can color by the first char.
- The core's failure messages show only the first difference (§9).

### 11.5 Packaging

- The tool targets `net11.0` only, and so does `SnapIt.Tool.Tests`, which references it. A machine without the .NET 11 runtime can still run the NativeAOT packages. Only the `any` fallback needs the runtime.
- Set `PackAsTool=true`, `ToolCommandName=snapit`, and `PublishAot=true`.
- Set `ToolPackageRuntimeIdentifiers=win-x64;linux-x64;osx-arm64;any`. This uses the RID-specific tool feature of the .NET 10 SDK. `any` is the CoreCLR fallback.
- `RuntimeIdentifiers` lists the three real RIDs too. Without it, `dotnet pack` fails with NETSDK1047 (no `win-x64` target in the assets file).
- `InvariantGlobalization=true`: the tool only uses ordinal string operations.
- AOT packages must be packed on the matching OS with `dotnet pack -r <RID>`, so CI needs a matrix.
- The commands, as they behave with SDK 11.0.100:
  - `dotnet pack src/SnapIt.Tool` gives the top-level package and the NativeAOT package of the RID of the machine it runs on. (The .NET 10 documentation says it gives only the top-level package.)
  - `dotnet pack src/SnapIt.Tool -r <RID>` gives the NativeAOT package of another RID with the same OS.
  - `dotnet pack src/SnapIt.Tool -r any -p:PublishAot=false` gives the CoreCLR fallback, which needs the .NET 11 runtime.
- The top-level package holds no program, only the list of the four RID packages. Installing it on Windows gives a `snapit.cmd` that starts the native `SnapIt.Tool.exe`.
- Publish order: push every RID-specific package first, and the top-level package last.
- The tool version should match the SnapIt library version. Nothing enforces this yet: neither project sets `Version`, so both are 1.0.0.
- Only `win-x64` and `any` were packed so far, on one machine. Nobody built the `linux-x64` and `osx-arm64` packages yet.
- Install with `dotnet tool install -g SnapIt.Tool`, or run without installing with `dnx SnapIt.Tool diff` (`dnx` takes the package ID, not the command name).
