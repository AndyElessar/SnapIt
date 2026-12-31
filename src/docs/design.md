# SnapIt design

SnapIt is a C# snapshot testing library. It supports MSTest, TUnit, NUnit and xUnit v3, on Microsoft.Testing.Platform (MTP) and on VSTest, and is compatible with NativeAOT.

## 1. Platform and scope

| Item | Decision |
| --- | --- |
| Library target frameworks | `net10.0;net11.0` |
| Test project target framework | `net10.0`. `SnapIt.TUnit.IntegrationTests` targets `net10.0;net11.0`, so each test run checks that two target frameworks run at the same time, with shared and with separate snapshot files (§7.4). `SnapIt.Tool.Tests` targets `net11.0`, like the tool (§11.5) |
| .NET SDK | 11.0.101 (pinned in `global.json`) |
| Test frameworks | MSTest ≥ 4.2, TUnit (stable), NUnit and xUnit v3 |
| Test platform | The tests of this repository run on MTP: NUnit with NUnit3TestAdapter's MTP runner (`EnableNUnitRunner=true`), xUnit v3 as `xunit.v3.mtp-v2`. VSTest works too (below). TUnit only runs on MTP |
| MTP extension | Two command-line options, `--snapit-accept` and `--snapit-track` (§8). The generator emits them into the test assembly, so the core does not reference the platform |
| NativeAOT | The core uses no reflection and sets `IsAotCompatible=true` |

- VSTest works because the core and the generated code do not use the test platform: argument values come from the test framework (§4). The automated tests do not cover VSTest. It was checked by hand with MSTest, NUnit and xUnit v3 (`xunit.v3.mtp-off`).

## 2. Solution layout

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
test/SnapIt.PackageSmoke/     Tests the packed SnapIt package as a NuGet consumer (not in SnapIt.slnx; CI runs it after dotnet pack)
```

- Users install one package, `SnapIt`. There are no adapter packages for each framework.
- The core does not depend on any test framework. Only generated code calls framework APIs, for example to read the argument values of a parameterized test (§4).
- To fail a test, the core throws an exception. Every framework treats it as a test failure.
- The `SnapIt.*.IntegrationTests` projects (one for each framework) reference the generator as an analyzer and import `build/SnapIt.targets`. So they use the same path as a package consumer.

## 3. Entry point

```csharp
return Snap(result);
```

- `Snap` is a static method on `SnapIt.Snapshot`.
- `build/SnapIt.targets` adds `<Using Include="SnapIt.Snapshot" Static="true" />` automatically. Set `SnapItImplicitUsings=false` to turn it off. The item is in a `.targets` file because a `.props` file cannot see the properties that the user's project file sets.
- `Snap()` returns a lazy builder. Methods on the chain of an asynchronous source only record settings. On a synchronous source the content is in memory, so whole-mode `From`/`To`/`Replace` run at the call (§5). The comparison runs when the builder is implicitly converted to `Task`, so test methods do not need `async`. Builders also have `GetAwaiter()`, so `await Snap(...)` works in async test methods.
  - Synchronous sources (`string`, spans, `ReadOnlySequence<byte>`, the JSON inputs other than `Stream`): the builder is a ref struct, uses synchronous IO, and returns a completed `Task`.
  - Asynchronous sources (`IAsyncEnumerable`, `Stream`, `TextReader`, `PipeReader`, an asynchronous writer): the builder is `AsyncWholeSnap`, or `AsyncLineSnap` after `Split`. It is a `readonly struct` and not a ref struct, because it runs a real async flow.
    - The builder records every step (§6) and only reads the source when the snapshot runs. `.WithCancellation(ct)` cancels reading.
    - After reading, the builder runs the same whole-mode and line-mode logic as for synchronous sources, so the results are the same.
    - A default builder, for example `default(AsyncWholeSnap)` or `default(WholeSnap)`, has no settings and throws `InvalidOperationException` when it is used.
- `SnapBinary(...)` is the entry point for binary snapshots (§6.4). It follows the same rules: a lazy builder (`BinarySnap`, or `AsyncBinarySnap` for an asynchronous source) that compares when it is converted to `Task` or awaited.
- If a `Snap()` call is not intercepted, its body throws `InvalidOperationException`. The message says that the generator is not enabled.
- A builder that is never converted to `Task` or awaited never compares anything, and the test passes. SNAP009 (§4) reports the common forms of this mistake at compile time.

## 4. Source generator

The generator uses C# interceptors to intercept every `Snap(...)`, `SnapLines(...)`, `SnapJson(...)` and `SnapBinary(...)` call. At compile time it writes the following into generated code:

- The class name, method name, and parameter names
- The snapshot directory, after applying `SnapItGlobalOptions` and `SnapItOptions`
- The project directory, read from the built-in `build_property.ProjectDir`
- The target framework, read from `build_property.TargetFramework`, and the `Per...` options of the attributes (§7.4)

The interceptors are in the `SnapIt.Generated` namespace. `build/SnapIt.targets` appends it to `InterceptorsNamespaces`.

The generator also writes one file with the call sites of the project, for `--snapit-track` (§8).

Argument values are only known at run time. Generated code reads them from the test framework and pairs them with the parameter names by index.

### Reading argument values

The generator describes each supported framework by its test attribute and a property path to the argument values (`src/SnapIt.Generator/TestFramework.cs`):

| Framework | Test attribute | Property path |
| --- | --- | --- |
| TUnit | `TUnit.Core.TestAttribute` | `TestContext.Current.Metadata.TestDetails.TestMethodArguments` |
| MSTest | `Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute` | `TestContext.Current.TestData` |
| NUnit | `NUnit.Framework.Interfaces.ISimpleTestBuilder` or `ITestBuilder` | `TestContext.CurrentContext.Test.Arguments` |
| xUnit v3 | `Xunit.v3.IFactAttribute` (also `Xunit.FactAttribute`, see below) | `(TestContext.Current.Test as IXunitTest).TestMethodArguments` |

- A test attribute matches when the attribute class, a base class, or one of its interfaces has the listed name. NUnit's `[Test]`, `[TestCase]`, `[TestCaseSource]`, `[Theory]` and `[Combinatorial]` share no base class, only the test builder interfaces.
- A path step can cast. Generated code uses `as`, so a different runtime type gives `null` values instead of an exception.
- `Xunit.FactAttribute` also exists in xUnit v2, which has no `TestContext`. Because the generator matches it, a parameterized xUnit v2 test reports SNAP004 ("xUnit v3 is required") instead of a confusing SNAP001.
- A project that uses a framework's test attribute always references that framework, so generated code can call its API directly. No runtime registration is needed, which keeps the code AOT-friendly.
- For parameterized tests, the generator checks that every property on the path exists in the referenced framework version (the first one static). If one is missing, the generator reports SNAP004 with the required version. It does not generate code that would not compile.
- Some properties on the path are `[Experimental]` (MSTest's `TestContext.Current` is one). The generator suppresses their diagnostic IDs in generated code.
- TUnit does not include an injected `CancellationToken` in the argument array. The runtime accepts arrays with or without it.
- Tests without parameters do not use the framework API, so they work with any version.
- Trade-off: generated code depends on the shape of the framework's API. If a framework renames these APIs, the generator must change with it. The SNAP004 check keeps such breaks readable.

The generator references `Microsoft.CodeAnalysis.CSharp` 5.0, so consumers need .NET SDK 10.0.100 or later. It also uses `PolyType.Roslyn`, a source-only package that is compiled into the generator, so nothing extra is packed.

### Recognizing test methods

- A method is a test method when one of its attributes matches the table above. This covers `[DataTestMethod]` (obsolete in MSTest 4, but it derives from `[TestMethod]`), `[TestCase]`, `[Theory]`, and custom attributes derived from them.
- A `Snap` call inside a lambda or local function belongs to the enclosing test method.

### Diagnostics

| ID | Severity | Condition |
| --- | --- | --- |
| SNAP001 | Error | `Snap` is called outside a test method and the chain has no `WithName`. With `WithName` (for example in a shared helper) the call is intercepted normally, using the enclosing class and member name as the default base name. The message says that the name must be different for each test that reaches the call. A constant name in a helper gives every calling test the same file. The run-time registry (§8) sees that as a retry of one snapshot and does not report it |
| SNAP002 | Warning | The snapshot value is a class/struct that does not override `ToString()`. The message suggests `SnapJson(value, jsonTypeInfo)` or a writer. Records, enums, tuples, anonymous types and BCL types override it. No warning when the static type is `object`, an interface, or a type parameter, because the runtime type is unknown |
| SNAP003 | Error | One test method (including its lambdas and local functions) contains more than one `Snap` call without `WithName` or `WithCaseName`. Reported on every such call after the first. The message suggests `.WithCaseName("...")`, which keeps the generated `{ClassName}.{MethodName}`, so renaming the class or method still renames the file |
| SNAP004 | Error | A parameterized test calls `Snap`, but the referenced test framework version does not have the API for reading argument values (for example MSTest before 4.2, or xUnit v2) |
| SNAP005 | Error | User code uses a type from the `SnapIt.Internal` namespace. An analyzer reports it, and it does not check generated code |
| SNAP006 | Error | A call to SnapIt's `Snap`/`SnapLines` cannot be resolved while the generator runs, so it would not be intercepted and would fail at run time. Two causes: another compile error in the call (the generator cannot tell this from the next cause, so the message names both), or an argument type that another source generator adds. Fix for the second: cast the argument, for example `Snap((object)value)`, or pass a writer as a lambda. The generic overloads (`SnapJson(value, jsonTypeInfo)` and the writers) are resolved by their shape instead (§5) |
| SNAP007 | Error | Two intercepted calls would use the same snapshot file: same snapshot directory and same compile-time name, ignoring case. Covers classes with the same name in different namespaces, overloads with the same parameter names, and equal constant `WithName`/`WithCaseName` values (after making them shell-safe). Unnamed calls in one method are left to SNAP003. Not checked when a non-constant `WithName`/`WithCaseName` decides the name |
| SNAP008 | Warning | A parameterized test has a parameter (or collection element) type that does not override `ToString()`, so every case would get the same file name. Not reported when the chain has `WithCaseName`. The message suggests overriding `ToString()` or building a case name from the parameters with `WithCaseName` |
| SNAP009 | Error | The result of a `Snap`/`SnapLines` chain is thrown away, so the comparison never runs and the test passes without checking anything (§3). Reported for an expression statement (`Snap(x);`, also in an async method without `await`), a `void` expression body (`void M() => Snap(x);`, `Action a = () => Snap(x);`), and a discard (`_ = Snap(x);`). Not reported when the result is stored and then never used (`Task t = Snap(x);` without `await`), which would need flow analysis |
| SNAP010 | Warning | A synchronous `Snap` gets a string collection whose static type is not exactly `IEnumerable<string>` (`string[]`, `List<string>`, `IReadOnlyList<string>`, ...). Its elements are joined without separators, which is rarely what `Snap(File.ReadAllLines(path))` means. The message suggests `SnapLines(...)`. To join on purpose, cast to `IEnumerable<string>` (`Snap((IEnumerable<string>)lines)`) or use `string.Concat`. Not reported when the static type is `IEnumerable<string>`, as for iterators and LINQ that stream tokens, nor for `ReadOnlyMemory` fragments. One exception: the result of `File.ReadLines` or `File.ReadLinesAsync` is reported, also for the asynchronous `Snap`. It has exactly that type, but its elements are lines. The rule is a list of two methods, so a method of the user that returns lines is not found |
| SNAP011 | Warning | A parameterized test (parameters other than `CancellationToken`) gives `WithCaseName` a compile-time constant, so every case gets the same file name. The message suggests building the name from the parameters, for example `WithCaseName($"after_{id}")`. The rule only checks whether the argument is constant, without flow analysis. The run-time registry (§8) also catches non-constant names that turn out equal |
| SNAP012 | Error | The writer of the synchronous `Snap(value, writer)` or `SnapBinary(value, writer)` is an `async` lambda or an `async void` method. Both run as `async void`. The snapshot then compares what the writer wrote before its first `await` that does not complete at once, and the test can pass on incomplete content. The message suggests the asynchronous writer, which has a `CancellationToken` parameter and returns `Task` (§5.4). A lambda is found by its `async` modifier, also when the call does not bind yet. A lambda without the modifier is also reported when its expression body is a `Task` or a `ValueTask`, as in `(w, v) => WriteAsync(w, v)`: the task is thrown away. A method is only found when it is in the source code of the test project, because a referenced assembly does not say that a method is `async` |
| SNAP013 | Error | An attribute gives a call `PerTargetFramework = true` (§7.4), but `build_property.TargetFramework` is missing, for example in a build without MSBuild. The file name needs the target framework. Without the error the call would use the shared file, and the result would depend on how the project was built. The rule does not see `PerTargetFramework()` on the builder, which throws at run time |
| SNAP014 | Warning | The interpolated string of `Snap($"...")` contains a value whose static type is an exception: `System.Exception`, a type that derives from it, or a type parameter with such a constraint. The handler formats the value with `ToString()`, which contains the stack trace after the exception is thrown. Only an exception that is the argument itself binds to `Snap(Exception?)` (§5.6). The message suggests `{e.Message}`, or `Snap(e)` for the exception by itself. The rule cannot tell if the exception was thrown, so it also reports a new exception, whose text has no stack trace. To use the text of `ToString()` on purpose, write `{e.ToString()}`. The rule reads the syntax of the argument, so it only finds a value of the interpolated string itself. It does not find a string that was made before the call (`Snap(text)`), an interpolated string that is added to another string, or a value whose static type is `object` or an interface |

- Every rule that names `Snap` also covers `SnapLines`, `SnapJson` and `SnapBinary`. The messages of SNAP001, SNAP003, SNAP006, SNAP007 and SNAP009 name the method that was called.
- SNAP002 and SNAP010 only check the one-argument `Snap(object?)` and `Snap(IEnumerable<string>)` overloads, so they never fire for a writer overload (§5.4, §6.4).
- A name belongs to one snapshot. A text snapshot, a JSON snapshot (`SnapJson`) and a binary snapshot with the same name count as the same snapshot, although their files differ in extension. This holds for SNAP003, SNAP007 and the run-time registry (§8). Use `WithCaseName` to keep several of them in one test.

### Generated-code-only APIs

Generated code is in the user's assembly, so the APIs it calls must be public. All of them are in the `SnapIt.Internal` namespace (`SnapFactory`, `SnapshotTarget`, ...) and are marked `[EditorBrowsable(EditorBrowsableState.Never)]`. SnapIt does not use `[Experimental]` for them: its meaning ("preview API, may change") is wrong here, and generated code would need `#pragma` to suppress it. SNAP005 enforces the rule at compile time.

## 5. Supported inputs

| Input | Initial mode | Notes |
| --- | --- | --- |
| `string`, `ReadOnlySpan<char>` | Whole | |
| `ReadOnlySpan<byte>` | Whole | Decoded as UTF-8. A leading byte order mark is ignored. Also takes `byte[]` |
| `ReadOnlyMemory<byte>` | Whole | Same as `ReadOnlySpan<byte>`. Also takes `Memory<byte>` |
| `ReadOnlySequence<byte>` | Whole | Same as `ReadOnlySpan<byte>`. A character (or the byte order mark) may span two segments |
| `IEnumerable<string>` / `IAsyncEnumerable<string>` | Whole | Each element is a fragment, and the fragments are concatenated. SNAP010 warns when a synchronous call gets a concrete collection such as `string[]`, which usually holds lines, and for the lines of `File.ReadLines`/`File.ReadLinesAsync` (§4) |
| `IEnumerable` / `IAsyncEnumerable` of `ReadOnlyMemory<char>` or `ReadOnlyMemory<byte>` | Whole | Same as above. UTF-8 fragments use a stateful decoder, so a character may span two fragments |
| `SnapLines(IEnumerable<string>)` / `SnapLines(IAsyncEnumerable<string>)` | Line | Each element is one line, also an empty one and also the last one: `["a", ""]` is the line `a` and an empty line. An element is cut at every `\n` it contains and nothing is dropped, so `"a\nb"` is two lines and `"a\n"` is `a` and an empty line. To snapshot text that ends with a newline, use `Snap(text).Split()`, not `SnapLines(text.Split('\n'))`: the last element of that split is an empty string, which is a line. The asynchronous version reads all elements before comparing, like an asynchronous source with `Split()` |
| `Stream` | Whole | Read as UTF-8, asynchronously |
| `TextReader` | Whole | Read asynchronously |
| `PipeReader` | Whole | Read as UTF-8, asynchronously, the same way as `Stream` (§5.2) |
| Interpolated string: `Snap($"...")` | Whole | Formatted with `InvariantCulture` through `InvariantInterpolatedStringHandler` (§5.3) |
| class / struct / record: `Snap(object? value)` | Whole | Uses `ToString()` with `CultureInfo.CurrentCulture` set to `InvariantCulture` during the call (§5.3). `null` becomes the text `null`. SNAP002 warns when the type does not override `ToString()` |
| `Exception`: `Snap(Exception? exception)` | Whole | The type, the message and the inner exceptions, without the stack trace (§5.6) |
| `Snap<T>(T value, SnapWriter<T> writer)` | Whole | The writer turns the value into text (§5.4) |
| `Snap<T>(T value, AsyncSnapWriter<T> writer)` | Whole | The same with an asynchronous writer, which runs when the snapshot runs (§5.4) |
| Any byte input with an `Encoding`: `Snap(bytes, encoding)` | Whole | Decoded with that encoding instead of UTF-8 (§5.5) |

JSON inputs use `SnapJson` and are listed in §5.1. Binary inputs use `SnapBinary` and are listed in §6.4.

- `IEnumerable<ReadOnlySpan<...>>` is not supported. Iterators cannot yield ref structs (CS9267), so such sources are rarely practical. Use the `ReadOnlyMemory` versions.
- The `ToString()` overload takes `object?`, not a generic `T`. A generic `Snap<T>(T)` would win overload resolution for every argument (identity conversion). A `List<string>` would then print its type name instead of using the `IEnumerable<string>` overload.
- SnapIt reads synchronous sources into memory before it compares, because whole mode needs the full content for `FromIndex`/`ToIndex`. It streams asynchronous sources chunk by chunk, unless `FromIndex`/`ToIndex`, `Replace`/`ScrubGuids`/`ScrubDateTimes` or `Split` need the full content (§6.1).
- SnapIt reads synchronous sources when `Snap()` is called, not when the snapshot runs. Only the comparison is lazy (§3).
  - At the call, SnapIt enumerates an `IEnumerable`, calls `ToString()`, serializes JSON and decodes UTF-8. `FromIndex`/`ToIndex` callbacks and `Replace` also run at once, so a `RegexMatchTimeoutException` comes from there.
  - So the `Snap()` call itself throws an exception that happens while reading, such as an iterator that throws or invalid JSON. Asynchronous sources return it as a faulted `Task`.
  - A test fails in both cases. `Assert.ThrowsAsync(() => Snap(...))` catches both, because it runs the call inside the lambda.
  - `WholeSnap` is not lazy. It must stay a ref struct to hold span sources, and a lambda cannot capture a ref struct. The only gain of a lazy version would be the same exception timing as asynchronous sources. Speed and memory would stay the same.
- The snapshot owns `Stream`, `TextReader` and `PipeReader` sources. SnapIt disposes them after reading, and it completes a `PipeReader`.
  - The reason is the lazy builder. SnapIt reads an asynchronous source when the snapshot runs. A test method with `return Snap(stream);` returns before that. So a `using` in that method would close the source before SnapIt reads it. Without a `using` and without this rule, a file handle would stay open until the garbage collector frees it.
  - So `return Snap(File.OpenRead(path));` is correct as it is. A test that needs the content again reads it into memory first and passes the bytes.
  - There is no option to leave the source open. Such an option can be added without a breaking change.
  - A builder that never runs (SNAP009, §4) does not dispose its source. A builder that runs twice reads a closed source the second time.
- SnapIt reads a `Stream` from its current position, as `StreamReader`, `Stream.CopyTo` and `JsonDocument.ParseAsync` do.
  - A seekable stream that has content and is at its end throws `ArgumentException` from the call. The usual cause is a test that writes content to a `MemoryStream` and does not set `Position = 0`. Without the check, the snapshot would be empty, and an accepted empty snapshot passes from then on.
  - The check is `CanSeek`, `Length > 0` and `Position >= Length`. SnapIt does not check a stream that cannot seek. A stream of length 0 is a valid empty snapshot.
  - SnapIt does not dispose a stream that it rejects, as with a `null` argument. The caller can set the position and pass the stream again.
  - SnapIt does not move the stream back to the start automatically. That would also change a position that the caller set on purpose, and nothing would show the change. `TextReader` and `PipeReader` sources cannot move back, so the sources would not behave the same.
  - The rule covers every `Stream` input: `Snap(Stream)`, `Snap(Stream, Encoding)`, `SnapJson(Stream)` and `SnapBinary(Stream)`.
- SnapIt reads a `Stream` as UTF-8 unless it starts with a byte order mark of another encoding.
- A byte input without an `Encoding` must be valid UTF-8 (§5.5).
- Generators do not see each other's output. `MyContext.Default.Type` comes from the System.Text.Json source generator. It does not exist while SnapIt's generator runs, so `SnapJson(value, MyContext.Default.Type)` does not bind yet. The same happens to a writer lambda whose body calls code that another generator adds.
  - SnapIt's generator then resolves the generic call itself and takes `T` from the first argument. In the final compilation the call binds to the same method.
  - The generator finds the overload from the method name and the number of arguments (two, or three with the options of `SnapJson`). It does not need the type of the second argument, which can be unknown. This is one reason why JSON has its own method name (§5.1).
    - `SnapJson` has one generic overload: `SnapJson<T>(T, JsonTypeInfo<T>, SnapJsonOptions)`.
    - `Snap` and `SnapBinary` each have two, the synchronous and the asynchronous writer (§5.4, §6.4). Their delegates have 2 and 3 parameters, so the generator counts the parameters of the lambda. It only reads the syntax for that.
    - The generator cannot tell the two apart when the writer is not a lambda and the generator cannot see its type, for example a static field that another generator adds. The call then reports SNAP006. The fix is to pass a lambda.
- `ReadOnlyMemory<byte>`, `ReadOnlySequence<byte>` and `PipeReader` have their own overloads. Without them they would bind to `Snap(object?)`, which prints the type name. `System.IO.Pipelines` is part of the shared framework on `net10.0` and later, so SnapIt needs no extra package.
  - A `Memory<byte>` or `ReadOnlyMemory<byte>` is the whole content, like a span, and not one fragment of a collection.
  - `SnapJson` and `SnapBinary` have the same overload, so the byte inputs of the entry points match. They have no `object` overload, so the call would be a compile error without it, not a wrong snapshot.
  - Every `ReadOnlySpan<byte>` overload of `Snap`, `SnapJson` and `SnapBinary` has `[OverloadResolutionPriority(1)]`. So an argument that converts to a byte span always binds to it, whatever else it converts to.
  - `Memory<char>` and `ReadOnlyMemory<char>` need no overload: their `ToString()` returns the text.
  - An `ArraySegment<byte>` converts to both a span and a memory. Without the priority the call would be ambiguous and would not compile. With it, the segment binds to the span.
  - A `byte[]` binds to the span overloads in C# 14, the default of `net10.0`, also without the priority. With the priority it does so in C# 13 too.
  - `Snap(ReadOnlySpan<char>)` has no priority. A `string` converts to a char span, so the priority would take `Snap($"...")` away from the interpolated string handler, and the text would no longer use `InvariantCulture` (§5.3).
  - So an `ArraySegment<char>`, and a `char[]` in C# 13, are ambiguous between the char span and `object` and do not compile. Use `.AsSpan()`. A `char[]` binds to the span in C# 14.

### 5.1 JSON (`SnapJson`)

`SnapJson` writes a value, or JSON that the test already has, as indented JSON. Every overload takes `SnapJsonOptions options = SnapJsonOptions.None` as its last parameter.

| Input | Builder | Notes |
| --- | --- | --- |
| `SnapJson<T>(T value, JsonTypeInfo<T>)` | `WholeSnap` | Serialized with `Utf8JsonWriter`. The indentation setting of the `JsonTypeInfo` is ignored. Non-ASCII text is kept as is unless the context sets its own encoder. NativeAOT-safe |
| `SnapJson(string)` | `WholeSnap` | The text must be one JSON value |
| `SnapJson(ReadOnlySpan<byte>)` | `WholeSnap` | UTF-8. Also takes `byte[]`. Must be one JSON value. A leading byte order mark is skipped |
| `SnapJson(ReadOnlyMemory<byte>)` | `WholeSnap` | Same as `ReadOnlySpan<byte>`. Also takes `Memory<byte>` |
| `SnapJson(ReadOnlySequence<byte>)` | `WholeSnap` | Same as `ReadOnlySpan<byte>`. A token (or the byte order mark) may span two segments |
| `SnapJson(Utf8JsonReader)` | `WholeSnap` | One JSON value from the reader's position (below) |
| `SnapJson(Stream)` | `AsyncWholeSnap` | UTF-8, read asynchronously when the snapshot runs, then disposed. Must be one JSON value. A leading byte order mark is skipped |
| `SnapJson(PipeReader)` | `AsyncWholeSnap` | Read through `PipeReader.AsStream()`, the same way as a `Stream` (§5.2), then completed |

- JSON has its own method name, like `SnapLines` and `SnapBinary`:
  - `Snap(string)` and `Snap(Stream)` already mean "this text as it is", so "format this JSON text" cannot be an overload of `Snap`.
  - A JSON overload on `Snap` would be hard to find, and the caller would have to wrap JSON text in a `Utf8JsonReader`.
  - All JSON snapshots have one name, so the options and the file extension (§7.1) follow one rule.
  - The generic overloads of `Snap<T>(T, X)` are only the writers. So the generator does not have to tell a `JsonTypeInfo<T>` from a writer (§5).
  - `Snap` has no alias for the value and reader overloads, so each task has only one way to write it.
- There is no `SnapJson(object)`. It would need reflection-based serialization, which is not NativeAOT-safe. `SnapJson(order)` is a compile error, and the fix is to add the `JsonTypeInfo`.
- The output format is the same for every input: indented with 2 spaces, with `\n` line endings on every OS, and escaped with `UnsafeRelaxedJsonEscaping`. The line ending is fixed because markers and index callbacks see the content before normalization (§6.1).
  - SnapIt keeps the property order unless `SortKeys` is set. It keeps duplicate keys.
  - Numbers keep their original text (`1.0` stays `1.0`).
  - SnapIt escapes strings again. So a `\u` escape of a non-ASCII character in the input becomes the character itself, for example `é`.
  - There are no options for indentation or escaping.
- `SnapJsonOptions` is a `[Flags]` enum with `None` and `SortKeys`.
  - The options are an argument of the entry point, not a method on the builder. All text snapshots share `WholeSnap`, and it does not know that its content is JSON. So `.SortKeys()` would need a separate `JsonSnap` type that repeats every method of `WholeSnap` and `AsyncWholeSnap`. With an argument, the entry point writes the final text at once and returns the builders that exist.
  - It is an enum because `SnapJson(json, true)` does not say what it does. A later option also needs no new parameter, and a new optional parameter on a public method is a binary breaking change.
  - `SortKeys` sorts the properties of every object by name, also in nested objects and in objects inside arrays. It is for content whose property order is not stable: the keys of a `Dictionary` or a `HashSet`, extension data, or the response of another service. Properties of a class are serialized in declaration order and do not need it.
    - The comparison is ordinal on the unescaped name, so the result is the same under every culture and on every OS.
    - Array elements keep their order, because the order of an array has a meaning in JSON.
    - Properties with the same name keep their relative order.
    - The value overload needs a second pass to sort. Only calls with `SortKeys` have this cost.
- Text, bytes, streams and pipes must be one JSON value. Anything but white space after it throws `JsonException`. These inputs are a whole document, and a snapshot that silently drops the rest would hide a bug. Only the reader overload stops after one value, because a reader has a position inside a larger document.
- `SnapJson(Utf8JsonReader reader)` takes the reader by value. The snapshot reads a copy, so the caller's reader does not move. To snapshot part of a document and then continue reading, the caller keeps its own reader.
  - SnapIt reads the same value as `JsonDocument.ParseValue(ref reader)`. For example, a new reader gives the first value, and a reader on a property name gives the value of that property.
  - SnapIt does not read or validate content after the value. Multiple top-level values (`AllowMultipleValues`, JSON Lines) are not supported.
  - SnapIt does not skip a byte order mark, because the caller made the reader.
  - `Utf8JsonReader` is a ref struct, so it cannot live across `await`. Create it and call `SnapJson` in the same synchronous part of the method.
- `SnapJson(Stream)` and `SnapJson(PipeReader)` parse the whole source when the snapshot runs. The parser needs the whole JSON, so memory grows with the content. (`Snap(Stream)` has bounded memory.) `WithCancellation` passes its token to the parser. There is no overload with an `Encoding`, because JSON input is UTF-8.
- Invalid or incomplete JSON throws the original `JsonException`, without wrapping. An example is a reader with `isFinalBlock: false` that ends inside a value. The original exception has the line and byte position of the error. The synchronous inputs throw from the `SnapJson()` call. A `Stream` throws when the snapshot runs, as every asynchronous source does (§5).
- The files are `*.expected.json` / `*.received.json` (§7.1).
- The synchronous inputs write into a pooled `IBufferWriter<byte>`. With a `MemoryStream`, the growth of the stream and the copies cost more than serializing (§8, "Measurements").
- JSON DOM types (`JsonDocument`, `JsonElement`, `JsonNode`) have no overload yet. They can be added to `SnapJson` without changing how `Snap(object?)` binds. Until then, use `SnapJson(element.GetRawText())` or `SnapJson(node.ToJsonString())`.
- There is no `HttpContent` overload. `SnapJson(await response.Content.ReadAsStreamAsync())` is one line already. An overload would also have to decide who disposes the response, and a text `Snap(HttpContent)` that reads the charset header would have to follow.

### 5.2 `PipeReader`

- SnapIt reads a `PipeReader` through `PipeReader.AsStream()`. So it shares the whole `Stream` path and gives the same results: byte order mark detection, chunked streaming, string-marker `From`/`To`, `Split()` and `WithCancellation`.
- The snapshot owns the reader, like a `Stream`. Disposing the stream completes the `PipeReader` after reading, on failure, and when a `To` marker stops reading early.
- SnapIt does not read the pipe directly. The stream costs one extra byte copy and some read round trips, about 1 to 2 ms for 10 MB. A direct reader would need its own read loop, cancellation, completion, and decoding across segments, for no noticeable gain.

### 5.3 Culture

Snapshot content must not depend on the culture of the machine that runs the test. So SnapIt formats numbers and dates with `InvariantCulture`, as it does for file names (§7.1).

- `Snap(object? value)`: SnapIt sets `CultureInfo.CurrentCulture` to `InvariantCulture` while `ToString()` runs, and restores it afterwards. This also covers the compiler-generated `ToString()` of a record and any nested `ToString()` call.
- `Snap($"...")`: `Snap(ref InvariantInterpolatedStringHandler handler)` takes the interpolated string before it becomes a `string`. The handler formats with `InvariantCulture`, and alignment and format strings (`{x,8:F2}`) work.
  - The format provider only reaches `IFormattable` values. Other values, such as records, are formatted with their own `ToString()`, which reads `CurrentCulture`. So every generic and `object` hole also runs with `CurrentCulture` set to `InvariantCulture`, the same way as `Snap(object?)`.
  - The compiler builds the handler in the user's assembly, so the handler must be public. It is in the `SnapIt` namespace (not `SnapIt.Internal`) and is hidden with `[EditorBrowsable(Never)]`.
  - Overload resolution: a non-constant interpolated string binds to the handler overload. A constant interpolated string (all holes are constant strings) is a `string` constant and binds to `Snap(string)`, with the same result.
- Not covered: text built before the call, such as `Snap(x.ToString())`, `Snap(string.Format(...))`, or a string variable that holds an interpolated string. These use the culture at the place where they are built.

### 5.4 Custom writers

A custom writer is for values that SnapIt cannot turn into text itself, for example a type that writes its own text format.

```csharp
public delegate void SnapWriter<in T>(TextWriter writer, T value);

Snap(order, (w, v) => v.WriteTo(w));
Snap(order, Writers.Order);   // a static field or method, to share one writer
```

- The caller passes the writer on each call, like `JsonTypeInfo<T>`. There is no registration by type and no global setting, because parallel tests could affect each other (§6.3). An explicit argument is NativeAOT-safe and does not change how `Snap(object?)` binds.
- `SnapWriter<T>` is a named delegate, like `IndexSelector` and `LinePredicate`, so a lambda, a method group and a static field all work. The parameter order `(writer, value)` follows `JsonSerializer.Serialize(writer, value)`.
- The writer runs when `Snap()` is called, like every synchronous source (§5). The result is a `WholeSnap`, so every whole-mode and line-mode operation is available. The `Snap()` call throws an exception from the writer as it is, without wrapping.
- Culture (§5.3): the `TextWriter` has `InvariantCulture` as its `FormatProvider`, and `CultureInfo.CurrentCulture` is `InvariantCulture` while the writer runs.
- Arguments: a `null` writer throws `ArgumentNullException` at once. A `null` value is passed to the writer as is. A writer that writes nothing gives an empty snapshot, which is valid.
- An asynchronous writer is for a serializer that only has an asynchronous API, or for a value that arrives asynchronously:

  ```csharp
  public delegate Task AsyncSnapWriter<in T>(TextWriter writer, T value, CancellationToken cancellationToken);

  Snap(report, (w, v, ct) => v.WriteToAsync(w, ct));
  ```

  - It is an overload of `Snap` and not a new method name. The name says what kind of snapshot it is, and the arguments say if it is synchronous or not, as for every other input. The two delegates differ in the number of parameters (2 and 3), so a lambda or a method group fits only one of them. This is why the writer must have the `CancellationToken` parameter.
  - The result is an `AsyncWholeSnap`. The writer runs when the snapshot runs, not when `Snap()` is called, like every asynchronous source (§5). The token is the one from `WithCancellation`.
  - SnapIt connects the writer to the comparison with a `Pipe`, and both run at the same time. The writer waits when the comparison is behind, so memory stays bounded as for a `Stream` (§6.1). A test can build this itself with a `Pipe`. The simpler way, a `MemoryStream` and `Position = 0`, holds the whole content in memory.
    - The text goes through the pipe as UTF-8, so it uses the whole `Stream` path. A lone surrogate becomes U+FFFD on the way, which is also what a snapshot file holds for it (§7.3).
    - The writer runs on a thread pool thread. A writer that only writes synchronously would otherwise block the thread that has to read.
  - It returns `Task`, not `ValueTask`. Most asynchronous serializer methods return `Task`, so `(w, v, ct) => v.WriteToAsync(w, ct)` needs no `async`.
  - Culture is the same as for the synchronous writer: the `TextWriter` formats with `InvariantCulture`, and `CurrentCulture` is `InvariantCulture` while the writer runs, also after an `await`.
  - An exception from the writer fails the snapshot as it is, without wrapping, as a faulted `Task`. A `null` writer throws `ArgumentNullException` from the call.
  - When a `To` marker stops reading early, the writer still runs to its end, and SnapIt drops what it writes after that. SnapIt does not cancel it, because a cancelled writer would turn a passing snapshot into an `OperationCanceledException`.
    - An exception that the writer throws after that point still fails the snapshot. The dropped writes do not throw, so such an exception comes from the test's own code.
  - SnapIt waits for the writer to end before the snapshot ends. When the token of `WithCancellation` is cancelled, it stops waiting and fails with `OperationCanceledException`. A writer that ignores the token then keeps running in the background, but it cannot hold the test.
  - SNAP012 (§4) reports an `async` lambda with two parameters as a writer. Such a lambda binds to `SnapWriter<T>` as an `async void` lambda, and the snapshot would compare before the lambda ends. The same holds for an `async void` method that is passed by name, and for a lambda whose expression body is a task.
- Not provided:
  - `Func<T, string>`: it would be the same as `Snap(Convert(value))`.
  - A package for a serializer such as MessagePack or Protobuf. SnapIt stays one package without third-party dependencies (§2). Only the integration tests and the AOT smoke test use these two, as examples of binary snapshots (§6.4).

### 5.5 Encodings

Every byte input has a second overload that takes an `Encoding`, for content that is not UTF-8:

```csharp
Snap(File.OpenRead("legacy.txt"), Encoding.Latin1);
Snap(bytes, Encoding.Unicode);
```

- Inputs: `ReadOnlySpan<byte>`, `ReadOnlyMemory<byte>`, `ReadOnlySequence<byte>`, `IEnumerable<ReadOnlyMemory<byte>>`, `IAsyncEnumerable<ReadOnlyMemory<byte>>`, `Stream` and `PipeReader`. Everything else about them (mode, ownership, streaming) is the same as without an encoding.
- The encoding only applies to the input. Snapshot files stay UTF-8 without a byte order mark (§7.3), because the CLI and git rely on one fixed encoding.
- Byte order marks: the content never replaces an explicit encoding. SnapIt skips a leading byte order mark of that encoding (it decodes to U+FEFF). It does not detect the byte order mark of another encoding and decodes it like any other bytes. The overloads without an encoding keep their behaviour: a `Stream` or `PipeReader` still switches encoding on a byte order mark.
- Characters may span fragments or segments, as with UTF-8.
- Invalid bytes follow the encoding's own fallback (replacement characters by default). To fail instead, pass an encoding created with `throwOnInvalidBytes`.
- Without an encoding, bytes that are not valid UTF-8 throw `InvalidDataException`. The message names `SnapBinary(...)` and `Snap(bytes, encoding)`.
  - With replacement characters, `Snap(File.ReadAllBytes("logo.png"))` would give a text snapshot, and different bytes would give the same text. A test would then pass after the content changed.
  - The rule applies to every byte input: span, memory, sequence, fragments, `Stream` and `PipeReader`. A synchronous input throws from the call. An asynchronous input throws when the snapshot runs.
  - A `Stream` or `PipeReader` can start with the byte order mark of UTF-16 or UTF-32. SnapIt then reads it in that encoding, with the fallback of that encoding.
  - An explicit `Encoding.UTF8` keeps replacement characters. Use it for text that you know has invalid bytes.
  - `InvalidDataException` is not a `SnapItException`, because the error is in the input. `JsonException` for invalid JSON follows the same rule.
- A `null` encoding throws `ArgumentNullException` at once.
- Code-page encodings (`Encoding.GetEncoding(1252)`) need `CodePagesEncodingProvider` registered by the test project, as everywhere in .NET.

### 5.6 Exceptions

`Snap(Exception? exception)` writes the parts of an exception that are the same on each machine:

```text
System.AggregateException: One or more errors occurred. (a) (b)
  ---> System.InvalidOperationException: a
    ---> System.ArgumentException: first line
         second line
  ---> System.IO.IOException: b
```

- Reason: after an exception is thrown, its `ToString()` contains the stack trace. The stack trace has file paths and line numbers, so the text is different on each machine. Without this overload an exception binds to `Snap(object?)`. SNAP002 does not report that, because `Exception` overrides `ToString()`.
- Content: for each exception, the type name, then `: ` and `Message`. When the message is empty, SnapIt writes the type name only, as `Exception.ToString()` does.
  - The type name is `GetType().ToString()`, which `Exception.ToString()` also uses. `FullName` is not stable for a generic exception type, because it has the assembly version of each type argument.
  - SnapIt does not write `StackTrace`, `Data`, `HResult`, `Source`, `HelpLink`, `TargetSite`, or a property of one exception type such as `ParamName`. `HResult` and `Source` can change with the platform or the assembly name. A test that needs more passes a writer (§5.4).
  - SnapIt does not scrub the message. A message that comes from the operating system or from the runtime can be different on another system or version. `Replace` (§6.3) and the `Per...` options (§7.4) are for that.
  - `CurrentCulture` is `InvariantCulture` while SnapIt reads the messages (§5.3), because a `Message` property can format its text when it is read.
- Inner exceptions: an `AggregateException` gives all its `InnerExceptions`, in their order. Every other exception gives its `InnerException`. SnapIt does not sort them, because a sort would hide a change in the order.
- Layout:
  - Each level of inner exceptions is 2 spaces deeper. The line of an inner exception starts with `---> `, the mark that `Exception.ToString()` uses.
  - The indent shows which exception an inner exception belongs to. `Exception.ToString()` has no indent, so the mark alone does not show that.
  - The other lines of a message with several lines start below the type name. An empty line gets no indent, so no line ends with spaces. An editor that removes such spaces would change an expected file.
  - Line endings are `\n` on every OS, also inside a message, for the same reason as for JSON (§5.1).
- The static type of the argument decides, as for every overload. An exception type binds to this overload, also a type parameter with an `Exception` constraint, and a type that has an implicit conversion to `Exception`. `Snap((object)e)` and `Snap(e.ToString())` give the text of `ToString()`, for a test that needs it.
  - The overload ignores a `ToString()` that the exception type overrides. Exception types of .NET such as `AggregateException` and `FileNotFoundException` override it and keep the stack trace, so an override does not show that the text is stable.
  - An exception type that also fits another overload is ambiguous and does not compile (CS0121). Examples are a type that implements `IEnumerable<string>` or `IAsyncEnumerable<string>`, and a type that has an implicit conversion to `string`. Cast it to one of the two types.
  - `null` becomes the text `null`, as for `Snap(object?)`.
- An exception in an interpolated string does not use the overload. `Snap($"{e}")` formats it with `ToString()`, and SNAP014 (§4) reports that.
  - The handler does not change that text. A check in the handler would use the run-time type: for a type that derives from `Exception`, the generic `AppendFormatted<T>(T)` of the handler wins over an overload for `Exception`. The rule of this section is the static type. Also, text of several lines does not fit in the middle of a line.
- Not provided: a public method that makes this text, for use in a writer. It can be added without a breaking change.

## 6. Modes and operations

A text builder has two states (binary snapshots have their own builders, §6.4). The type system limits which operations each state allows, so misuse fails at compile time:

```text
Snap(x)         → whole mode  WholeSnap / AsyncWholeSnap : .Split() / From/To (string) / FromIndex/ToIndex / Replace / ScrubGuids / ScrubDateTimes / With*
                                                           (async only) .WithCancellation
  .Split(...)   → line mode   LineSnap / AsyncLineSnap   : Include / Exclude / From/To (LinePredicate) / Replace / ScrubGuids / ScrubDateTimes / With*
```

All operations form a pipeline in call order. `From`/`To` always keep their markers (both ends inclusive) in both modes. Only `ToIndex` has an exclusive end, and its name says that it works on an index.

The line mode builders also have `From(string)` and `To(string)`, but code cannot call them. They are `[Obsolete]` with `error: true`, and IntelliSense does not show them. Without them, a marker text in line mode, `Split().From("#region")`, gives "cannot convert from 'string' to 'LinePredicate'". With them, the compiler gives an error that names the fix, `From(Line.Contains("..."))`. They do not match text themselves (§6.2). One cost: `From(null)` is now ambiguous. No test needs that call.

### 6.1 Whole mode

- String-marker `From("start")` / `To("end")`:
  - The markers are kept (both ends inclusive), as in line mode. Only the first match counts, and matching is ordinal.
  - Each call narrows the current content in call order and searches only what earlier calls kept. `.From("a").To("b")` finds the first `b` at or after the first `a`. `.From("a").From("b")` finds the first `b` after the first `a`.
  - SnapIt matches markers against the content before it normalizes line endings.
  - If a marker is not found, the snapshot fails with `SnapshotFilterException`.
  - An empty or `null` marker throws `ArgumentException` at once.
- `FromIndex(s => ...)` / `ToIndex(s => ...)`: for cases that a string marker cannot express (`LastIndexOf`, the n-th match, a computed position).
  - `FromIndex`: the returned index is the start, inclusive. `ToIndex`: the returned index is the end, exclusive, like a C# `Range`.
  - The callback sees the content as narrowed by earlier calls. So `ToIndex` then `FromIndex` searches only the content before the `ToIndex` end.
  - The callback type is `IndexSelector` (`int (ReadOnlySpan<char> content)`). `Func<ReadOnlySpan<char>, int>` is not usable before C# 13, and a named delegate documents the -1 convention.
  - If a callback returns -1, or an index outside `0..length`, the snapshot fails with `SnapshotFilterException`.
  - These are not overloads of `From`/`To`. An index-based `To(s => s.IndexOf("x") + "x".Length)` cuts the content without an error when the marker is missing, because `-1 + length` is a valid index. IntelliSense would also list both forms side by side with different end semantics. The string-marker form covers the common case and fails clearly.
- Synchronous sources: the whole content is already in memory, so `From`/`To`/`FromIndex`/`ToIndex` run at once. SnapIt reports a failure (marker not found, bad index) when the snapshot runs, as a faulted `Task`, like every other failure. It skips later filters and writes no received file.
- Asynchronous sources:
  - When the chain has only string markers (no `FromIndex`/`ToIndex`, `Replace` or `Split`), SnapIt streams the source in chunks, so memory does not grow with the content. A marker may span chunks. SnapIt stops reading the source when a `To` has found its marker and every marker before it is found too. If a marker is not found, SnapIt deletes the received file.
  - With `FromIndex`/`ToIndex`, `Replace` or `Split`, SnapIt reads the source whole. Then all steps run in call order with the same in-memory implementation as synchronous sources. There is no ordering restriction between string markers, index filters and `Replace`. (`Replace` cannot stream, because a match may span chunks.)
  - The two string-marker implementations (streamed and in memory) must give the same result. Equivalence tests check this.
- `Include` and `Exclude` are not available in whole mode.
- There is no setting for the chunk size or the buffer size, and no separate chunk mode. String markers stream on their own, so nobody has to pick a size. A setting can be added without a breaking change if someone needs it.
- Text is always handled as chars. There is no byte-based `AsBytes()`: it would need a second, byte-based comparison path for little gain.

### 6.2 Line mode (`Split`)

- `Split()`: splits on `\r\n`, `\n`, and `\r`.
- `Split(params ReadOnlySpan<string> separators)`: custom separators, for example `.Split("\r", "\r\n")`. At each position the earliest separator wins. When several start at the same position, the longest wins. At least one separator is required, and none can be empty or `null` (`ArgumentException`).
- A separator at the very end does not start an empty last line.
- Every kept line ends with `\n`, also the last one, as lines in a text file do. So a received file of line mode ends with a newline, and no kept line gives an empty file.
  - SnapIt does not join the lines with `\n` between them. The comparison ignores one final newline (§7.3), so an empty last line would not be compared. Lines `a` and an empty line would be `a\n`, the same as the single line `a`. Content `a\n\n` would match an expected file `a` with `Split()` but not without it. With a newline after every line, the two are `a\n\n` and `a\n`, and `Split()` alone never changes the result of a snapshot.
- `Exclude(l => ...)`: removes matching lines.
- `Include(l => ...)`: keeps only matching lines, the opposite of `Exclude`. When no line matches, the result is empty. That is not an error, as with an `Exclude` that removes every line.
- Line-based `From(l => ...)` / `To(l => ...)`:
  - The result includes the marker lines (both ends inclusive).
  - `From` only: takes everything to the end. `To` only: takes everything from the start.
  - SnapIt takes only the first matching block.
  - If a marker is not found, the snapshot fails with `SnapshotFilterException` when it runs, and SnapIt deletes the partly written received file.
- Filters run in call order, and each filter only sees the lines that earlier filters kept. For example, `Exclude` before `From` can hide a marker line, and `Exclude` after `From`/`To` filters inside the block.
- Whole-mode `From`/`To`/`FromIndex`/`ToIndex` before `Split()` run first.
- Line mode has no string-marker `From`/`To` that matches text. "The line that contains `x`" is a different meaning from whole mode's "starting at `x`", and one name must not have two meanings. `From(Line.Contains("x"))` says which meaning the test uses. The `From(string)` and `To(string)` overloads of the builders only give a compile error that names this form (§6).
- Line predicates use the `LinePredicate` delegate: `bool (ReadOnlySpan<char> line)`.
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
  - `Line` is in the `SnapIt` namespace, which is not imported automatically (only `SnapIt.Snapshot` is, as a static using, §3). So it needs `using SnapIt;`. The same holds for `Replacement` and the builder types.
- SnapIt processes one line at a time and holds only that line. It stops reading when a `To` has found its marker and every `From`/`To` before it is found too.
- Each filter call returns a new builder, so a builder that is reused for two chains is not changed by either.
- `Replace` (§6.3) is a step of the same pipeline: it changes each line, and later filters see the changed line.

### 6.3 Replace (scrubbing)

`Replace` masks volatile data such as IDs, dates and machine paths, so the snapshot stays stable. It is available on all four text builders.

- `Replace(Regex regex, string replacement)`: same semantics as `Regex.Replace`, including `$1`, `${name}` and `$$` in the replacement.
  - It takes a `Regex`, not a pattern string. So `[GeneratedRegex]` and `RegexOptions` work, and the pattern is not parsed again on every call. `[GeneratedRegex]` on a partial property (C# 13) is recommended. A plain `Regex` also works under NativeAOT, where it uses the interpreter.
- `Replace(string oldValue, string newValue)`: plain text, ordinal.
- `Replace(Regex regex, MatchEvaluator evaluator)`: same semantics as `Regex.Replace(string, MatchEvaluator)`, for replacements that are computed from the match. The caller owns any state that the evaluator keeps. In line mode SnapIt calls it for the matches of every line, and a builder that runs twice calls it twice.
- `Replace(params ReadOnlySpan<Replacement> replacements)`: applies reusable replacements in order (see "Sharing scrubbers" below). The same as calling `Replace` once for each.
- `ScrubGuids()`: replaces GUIDs with numbered placeholders (see "Built-in scrubbers" below).
- `ScrubDateTimes()`: replaces ISO 8601 date-times with numbered placeholders (see "Built-in scrubbers" below).
- Argument checks: a `null` `regex`, `replacement`, `newValue`, `evaluator` or `Replacement` throws `ArgumentNullException`. An empty or `null` `oldValue` throws `ArgumentException`. (`string.Replace` treats a `null` new value as empty, but SnapIt rejects `null` everywhere.)
- No match is not an error: content without a GUID is normal for a GUID scrubber. (Missing `From`/`To` markers fail because the output would be wrong.)
- `Replace` runs in call order with the other steps, and later steps see the replaced content. `.Replace(...).From("x")` searches the replaced content, and `.From("x").Replace(...)` only replaces inside what `From` kept.
- Whole mode:
  - SnapIt normalizes line endings to `\n` before matching, so `(?m)\d+$` and a plain `"a\nb"` also match CRLF content. It normalizes a plain `oldValue` too, so `"a\r\nb"` matches as well. Snapshots are compared after normalization (§7.3), so this changes no result. As a result, string markers after a `Replace` see `\n` only.
  - Matches may span lines. A whole-mode `Replace` before `Split()` is applied first.
  - Synchronous sources replace at once, like `From`/`To`. Asynchronous sources are read whole (§6.1).
- Line mode: `Replace` is applied to each line, so a match never spans lines. A replacement that contains `\n` is written as is, and the line is not split again.
- Exceptions from the regex (for example `RegexMatchTimeoutException`) are not wrapped. They follow the same timing as a `FromIndex` callback (§5).
- Sharing scrubbers: a `Replacement` holds one replacement and works on all four text builders. So a set of scrubbers is one `static readonly Replacement[]` that every test passes to `Replace` (example in the README).
  - The builders are different types (two of them ref structs), so one extension method cannot cover all of them. That is why `Replacement` exists. There is no global setting, because parallel tests could affect each other.
  - A `Replacement` is immutable, so tests that run in parallel can share it. It checks its arguments when it is created. On each builder it does exactly what the matching `Replace` overload does there.
- Built-in scrubbers: `ScrubGuids()` and `ScrubDateTimes()` on all four text builders, and `Replacement.Guids` and `Replacement.DateTimes` for a shared array.
  - Each GUID becomes `Guid_1`, `Guid_2`, ... in order of first appearance. The same GUID always gets the same number (ignoring case), so the snapshot still shows that two places hold the same ID. The format follows Verify, and needs no quoting anywhere.
  - Only the hyphenated form is matched (`3f2a8c1e-...`, 8-4-4-4-12 hex digits), and only when it is not part of a longer run of letters or digits. An underscore can touch it (`id_3f2a8c1e-...`), which `\b` would not allow. The 32-digit form without hyphens is not matched, because it cannot be told from a hash. Braces around a GUID stay.
  - Numbering starts again for each call and each run. It covers the whole content in whole mode and all lines in line mode. A builder that is reused does not continue the numbers of an earlier run. `Replacement.Guids` and `Replacement.DateTimes` are shared instances, and their numbering state is created for each run.
  - Each date-time becomes `DateTime_1`, `DateTime_2`, ... by the same rules. GUIDs and date-times are counted separately.
  - Only ISO 8601 date-times are matched: `yyyy-MM-ddTHH:mm:ss`, then an optional fraction of any length, then an optional `Z` or offset (`+08:00` or `+0800`). System.Text.Json writes this format, and so do the `"O"` and `"s"` format strings. The format does not depend on the culture.
    - As for a GUID, the match must not be part of a longer run of letters or digits. The fraction is never split to get a match: `2026-12-31T18:48:11.5x` is not matched, because a match up to the seconds would leave `.5x` in the snapshot. An offset that a letter or digit follows is not part of the match: `...11+08:00x` becomes `DateTime_1+08:00x`.
    - A comma does not start a fraction, although ISO 8601 permits it. In `2026-12-31T18:48:11,200,OK` the `200` can be the next field, and SnapIt must not remove it.
    - A sign that starts the next date is not an offset: `2026-12-31T18:48:11-2027-01-01T00:00:00` becomes `DateTime_1-DateTime_2`.
    - The plus sign of an offset can be `\u002B`. The default encoder of System.Text.Json writes it that way inside a JSON string. Other encodings of the plus sign (HTML, URL) are not matched as an offset, so the offset stays in the snapshot.
    - SnapIt checks the shape only, so `9999-99-99T99:99:99` also matches. A default value (`0001-01-01T00:00:00`) is replaced like every other value.
    - `Snap($"{created}")` writes the format of the invariant culture (§5.3), which is not matched. Write `{created:O}`.
  - Other date formats are not matched: there are too many, and they depend on the culture. The same applies to a time without a date, a space in place of `T`, and a time without seconds. A date without a time (`2026-12-31`) is not matched either, because it is often stable data, such as a birthday. Use `Replace(regex, "<date>")` for these.
  - A date-time with `Z` or an offset is an instant, and the same instant always gets the same number. So `2026-12-31T18:48:11Z`, `2026-12-31T18:48:11+00:00` and `2027-01-01T02:48:11+08:00` share one number. If SnapIt compared the text, the numbers would depend on the time zone of the machine.
    - A date-time without an offset has no instant. SnapIt compares its text, and it is never equal to a date-time with an offset. The same applies to a date-time whose date or time fields are out of range.
    - Zeros at the end of the fraction are ignored: `"O"` always writes 7 digits, and System.Text.Json drops the zeros at the end. The other digits are compared as text, so digits after the seventh also count.
  - The numbers are stable only when the test fixes which date-times are equal. Two values that the code reads from the clock one after the other can be equal in one run and different in the next. Then the numbers change. For such values, use a fixed `TimeProvider`, or `Replace(regex, "<date>")`. GUIDs do not have this problem, because two new GUIDs are never equal.
- "Ignore whitespace" and similar comparison options are not separate flags. Use `Replace`.

### 6.4 Binary mode (`SnapBinary`)

`SnapBinary` compares bytes exactly, for example to check that a wire format does not change. A text snapshot of the same data is possible with a `SnapWriter<T>` (§5.4) and is easier to review, so use binary mode only when the bytes themselves matter.

| Input | Builder | Notes |
| --- | --- | --- |
| `SnapBinary(ReadOnlySpan<byte>)` | `BinarySnap` | Also takes `byte[]` |
| `SnapBinary(ReadOnlyMemory<byte>)` | `BinarySnap` | Also takes `Memory<byte>` |
| `SnapBinary(ReadOnlySequence<byte>)` | `BinarySnap` | |
| `SnapBinary(IEnumerable<ReadOnlyMemory<byte>>)` | `BinarySnap` | The fragments are concatenated. Enumerated when `SnapBinary()` is called |
| `SnapBinary<T>(T value, SnapBinaryWriter<T> writer)` | `BinarySnap` | The writer runs when `SnapBinary()` is called |
| `SnapBinary<T>(T value, AsyncSnapBinaryWriter<T> writer)` | `AsyncBinarySnap` | The writer runs when the snapshot runs (below) |
| `SnapBinary(Stream)` | `AsyncBinarySnap` | Read asynchronously when the snapshot runs, then disposed |
| `SnapBinary(PipeReader)` | `AsyncBinarySnap` | Read through `PipeReader.AsStream()`, the same way as a `Stream` (§5.2), then completed |
| `SnapBinary(IAsyncEnumerable<ReadOnlyMemory<byte>>)` | `AsyncBinarySnap` | The fragments are concatenated. Read when the snapshot runs, fragment by fragment, so memory stays bounded |

```csharp
public delegate void SnapBinaryWriter<in T>(IBufferWriter<byte> writer, T value);

SnapBinary(order, (w, v) => MessagePackSerializer.Serialize(w, v));   // MessagePack
SnapBinary(parcel, (w, v) => v.WriteTo(w));                           // Protobuf
```

- A separate method name is needed: `Snap(ReadOnlySpan<byte>)` and `Snap(Stream)` already mean UTF-8 text.
- `IBufferWriter<byte>` is what binary serializers write to (`MessagePackSerializer.Serialize`, Protobuf's `IMessage.WriteTo`, `Utf8JsonWriter`).
- The builders only have `WithName`, `WithCaseName` and `WithExtension` (and `WithCancellation` on `AsyncBinarySnap`). There is no `From`/`To`/`Split`/`Replace`, because they work on text.
- Writer arguments follow §5.4: a `null` writer throws at once, a `null` value is passed on, and writing nothing gives a valid empty snapshot. Culture is not changed.
- Files are `*.expected.bin` / `*.received.bin` (§7.1). SnapIt compares them byte by byte without any normalization (§7.3).
- Git: a repository that normalizes line endings (`* text=auto`) can change the `\r\n` bytes of a `.bin` file that has no NUL bytes. So users must mark the files as binary in `.gitattributes`: `*.expected.bin binary`. A binary snapshot with its own extension needs its own line, for example `*.expected.msgpack binary`.
- The byte inputs are the same as those of `Snap` (§5), so a test that has bytes in any of these forms can pass them as they are. The span overload has `[OverloadResolutionPriority(1)]`, so an `ArraySegment<byte>` binds to it (§5).
- `WithExtension("msgpack")` gives the files the extension of the format, so a tool that opens the file knows it (§7.1).
- `SnapBinary<T>(T value, AsyncSnapBinaryWriter<T> writer)` is the asynchronous writer. It returns an `AsyncBinarySnap` and follows the rules of the asynchronous text writer (§5.4), except that SnapIt does not change the culture.

  ```csharp
  public delegate Task AsyncSnapBinaryWriter<in T>(Stream stream, T value, CancellationToken cancellationToken);

  SnapBinary(order, (s, v, ct) => JsonSerializer.SerializeAsync(s, v, OrderContext.Default.Order, ct));
  ```

  - It writes to a `Stream`, not to a `PipeWriter`. Every asynchronous serializer takes a `Stream`. Each write to this stream also flushes, and the flush makes the writer wait for the comparison. A writer that got the `PipeWriter` and did not call `FlushAsync` would hold the whole content in memory.

## 7. Snapshot files

### 7.1 Naming

- Default format: `{ClassName}.{MethodName}@{param}={value}@{param}={value}...`
  - Accepted snapshot: `*.expected.txt`
  - Snapshot produced by this run: `*.received.txt`
  - JSON snapshots (`SnapJson`, §5.1) use `*.expected.json` and `*.received.json`, so editors and code review show them as JSON.
  - Binary snapshots (§6.4) use `*.expected.bin` and `*.received.bin`.
  - The entry point alone decides the extension: `Snap` and `SnapLines` give `.txt`, `SnapJson` gives `.json` and `SnapBinary` gives `.bin`. Later steps do not change the extension. So `SnapJson(json).From("\"items\"")` or `.Split()` can leave content that is not valid JSON in a `.json` file. An editor can show errors in such a file. The comparison works as usual.
  - A name belongs to one snapshot whatever its extension (§4).
  - `WithExtension("xml")` on any builder replaces the extension of that snapshot: `*.expected.xml` and `*.received.xml`. Editors and code review then highlight the content, and a binary file opens in the tool for its format (`msgpack`, `png`).
    - The extension replaces the default one. A form that keeps it (`*.expected.msgpack.bin`) would not help, because tools look at the last extension.
    - It is letters and digits only. SnapIt drops one leading dot, so `".xml"` and `"xml"` are the same. Anything else throws `ArgumentException`. With a dot inside (`tar.gz`), the tool could not cut the name from the file name (§11.1).
    - The caller sets it on each call, and `SnapItOptions` has no setting for it. The extension belongs to the content, and one class often has snapshots of several kinds.
    - It does not change how SnapIt compares. The entry point still decides that: `Snap(...).WithExtension("bin")` is compared as text.
    - Two snapshots with the same name and different extensions fail at run time, like a text and a binary snapshot with the same name (§8).
  - A tool that formats the JSON files of a repository (for example Prettier in a commit hook) can change an expected file. Line endings and a final newline do not matter (§7.3), but a mismatch occurs when the tool puts a short array on one line. Such tools must ignore `*.expected.json`.
- File names only use characters that need no quoting or escaping in PowerShell or bash: letters, digits, and `. _ - + = @`. Letters and digits are those of any language (`char.IsLetterOrDigit`), so a value such as `中文` stays readable in the file name.
  - `@` separates the parameter part. It never appears in class, method, or parameter names, and in values it becomes `_`, so the parameter part can always be parsed.
  - Brackets, commas, parentheses, and spaces are avoided: `[` `]` are wildcards in both shells, and `,` splits arguments in PowerShell.
- Nested classes: `Outer.Inner.Method`
- Generic classes: type arguments are dropped.
- Inheritance: SnapIt uses the name of the class that declares the test method. An interceptor is a static method and does not get `this`, so it cannot use the run-time type. All subclasses compare with one file. For one file for each subclass, the test adds the class name: `WithCaseName(GetType().Name)`.
- Argument value format:
  - Uses `IFormattable.ToString(null, InvariantCulture)`. `null` becomes `null`.
  - Arrays and collections are joined with `+` (for example `p1=1+2+3`).
  - Any character other than a letter, digit, or `. _ - + =` becomes `_`. Values longer than 50 chars are cut.
  - Parameters of type `CancellationToken` are always excluded.
- `WithCaseName(name)`: replaces the whole parameter part with `@{name}`. An empty string removes the parameter part.
  - It has two uses. One is a short name for a test case whose parameter values are long (cut at 50 chars) or do not format well. The other is a name for each of several snapshots in one test method (`.WithCaseName("after")`).
  - In a parameterized test, build the name from the parameters (`WithCaseName($"after_{id}")`), so each case keeps its own file (SNAP011, §4).
- `WithName(name)`: replaces only the `{ClassName}.{MethodName}` part and keeps the parameter part. A blank name throws `ArgumentException`. It is mainly for `Snap` outside a test method (SNAP001), for example in a shared helper. Such a helper builds the name from its caller, for example with a `[CallerMemberName]` parameter and a prefix that tells the test classes apart.
- There is no separate "variant" method for several snapshots in one test. `WithCaseName` already covers it and keeps the generated `{ClassName}.{MethodName}`, which follows renames.
- Names given to `WithName` / `WithCaseName` follow the same shell-safe character rule (other characters become `_`), without the 50-char limit.
- `WithName` and `WithCaseName` each replace only their own part, so they can be combined in any order.

| Test | File name |
| --- | --- |
| `MyTest.Basic()` | `MyTest.Basic.expected.txt` |
| `MyTest.WithArgs("value1")` | `MyTest.WithArgs@p1=value1.expected.txt` |
| `MyTest.Mixed(2.5, "a/b")` | `MyTest.Mixed@number=2.5@text=a_b.expected.txt` |
| `.WithCaseName("Name1")` | `MyTest.Method@Name1.expected.txt` |
| `.WithName("Shared.Helper")` | `Shared.Helper.expected.txt` |

### 7.2 Location

- Default: the directory of the test class source file.
- `[assembly: SnapItGlobalOptions(Directory = "...")]`: a relative path is based on the project directory, followed by the path of the test class file relative to the project.
- `[SnapItOptions(Directory = "...")]` goes on a class or on a method.
- The options stack from the outside in: the global option, then the classes from the outermost to the innermost, then the method. SnapIt appends each level to the level before it. So one sentence gives the whole rule, and a level never repeats the path of the level above it.
  - With the global option: `<project>/<global>/<path of the class file in the project>/<outer class>/<inner class>/<method>/`.
  - Without it: `<directory of the class file>/<outer class>/<inner class>/<method>/`.
  - An absolute path at one level drops every level before it, as `Path.Combine` does. SnapIt still appends the levels after it.
  - `..` is allowed at every level. SnapIt does not check that the result stays inside the project.
  - The method level is the method that contains the `Snap` call in its body, also when the call is inside a lambda or a local function. An attribute on the lambda or local function itself does not count. A shared helper that is not a test method (with `WithName`, SNAP001) can have the attribute too.
- If the global option is set but the project directory is unknown (`build_property.ProjectDir` missing, i.e. not an MSBuild build), the global option is ignored.
- The generator writes the source directory, project directory, and option values into generated code.
- Missing directories:
  - The root must exist: the project directory when the global option applies, and otherwise the directory of the test class file. If it does not exist (for example, when only build output is run on another machine), SnapIt throws `SnapshotConfigurationException`. It tries no fallback location.
  - SnapIt creates the snapshot directory when it does not exist, so a new option works on the first run.

| Option | Test class file | Snapshot directory |
| --- | --- | --- |
| none | `<proj>/Features/OrderTests.cs` | `<proj>/Features/` |
| `[SnapItOptions(Directory = "Snapshots")]` on the class | `<proj>/Features/OrderTests.cs` | `<proj>/Features/Snapshots/` |
| The same, and `[SnapItOptions(Directory = "Slow")]` on the method | `<proj>/Features/OrderTests.cs` | `<proj>/Features/Snapshots/Slow/` |
| `[assembly: SnapItGlobalOptions(Directory = "Snapshots")]` | `<proj>/Features/OrderTests.cs` | `<proj>/Snapshots/Features/` |
| The global option, and `[SnapItOptions(Directory = "Orders")]` on the class | `<proj>/Features/OrderTests.cs` | `<proj>/Snapshots/Features/Orders/` |

### 7.3 Format

- Encoding: UTF-8 without a byte order mark.
  - UTF-8 cannot hold a lone surrogate, for example from a string that was cut in the middle of an emoji. The file has U+FFFD in its place.
  - The comparison treats a lone surrogate in the content as that U+FFFD. Otherwise such a snapshot would still fail after it was accepted. So the content `"a\uD83Db"` matches the same file as a content that has U+FFFD in that place.
  - A high surrogate at the end of one chunk and a low surrogate at the start of the next are a pair. The encoder that writes the file treats them the same way.
  - SnapIt only checks this where the two sides differ, so a match does not pay for it.
- SnapIt always writes files with `\n`. It normalizes both sides to `\n` before comparison.
- The comparison ignores the final newline.
- Binary snapshots (§6.4) are written and compared as they are: no encoding, no newline handling, and a different length is a mismatch.

### 7.4 Separate files for each environment

By default, a snapshot has one expected file for every environment that runs the test. Three options give it separate files:

| Option | Part of the file name | Read |
| --- | --- | --- |
| `PerTargetFramework` | The MSBuild property `TargetFramework` of the test project: `net10.0`, `net10.0-windows` | At compile time, by the generator |
| `PerOperatingSystem` | `windows`, `linux` or `macos` | At run time |
| `PerArchitecture` | The architecture of the test process in lower case: `x64`, `x86`, `arm64`, `arm` | At run time |

- Set an option in two ways:
  - As a property of `[assembly: SnapItGlobalOptions]`, or of `[SnapItOptions]` on a class or a method. For each option, the innermost level that sets it decides. So `PerTargetFramework = false` on a method replaces `true` on its class or on the project.
  - As a method of the builder: `Snap(value).PerOperatingSystem()`. The method replaces the value of the attributes for that call. `PerOperatingSystem(false)` removes the option.
- Each option is a `bool` of its own, not a value of one flags enum. With an enum, an inner level would replace the whole set, and it could not change one option only.
- The parts are the last parts of the name, always in the order of the table: `{name}.{TargetFramework}.{os}.{architecture}.expected.txt`. The received file has the same parts.
  - The order of the calls and of the attribute properties does not change the order of the parts.
  - `WithName` and `WithCaseName` do not replace the parts.
  - The tool reads the parts as a part of the name (§11.1). So `--filter "*.net10.0"` selects one target framework.
  - The files of one snapshot are next to each other in the directory.
- When the expected file of an environment does not exist, SnapIt does not use a file with fewer parts in its place. Each environment needs its own expected file, also when the content is the same. A fallback would need a second file open, and it would not be clear which file an accepted snapshot replaces.
- SnapIt does not move or delete the old expected file when a snapshot gets an option. Accept the new files and delete the old one. `snapit orphans` (§11.6) lists the old file.
- The build configuration (Debug or Release) has no option. When the content depends on it, put it in the name with `WithCaseName`.

| Options | Expected file |
| --- | --- |
| none | `MyTest.Basic.expected.txt` |
| `PerTargetFramework` | `MyTest.Basic.net10.0.expected.txt` |
| `PerOperatingSystem`, in a parameterized test | `MyTest.WithArgs@p1=value1.linux.expected.txt` |
| All three | `MyTest.Basic.net10.0.windows.x64.expected.txt` |

#### Target framework

A test project with several target frameworks runs one test process for each, and `dotnet test` runs them at the same time. So the target framework is the only one of the three whose test runs can use one directory at the same time.

- The generator writes the target framework into the generated code of every call. `build/SnapIt.targets` makes the property visible to the compiler.
  - The builder method needs the value at run time, also when the builder is in a variable and the generator cannot see the call.
  - A call without the option does not use the value.
- The value is not the version of the runtime that runs the test. That version changes with roll-forward and from one machine to the next, so the file name would not be stable. A `net10.0` build that runs on .NET 11 uses the `net10.0` files.
- If the property is missing, an attribute with `PerTargetFramework = true` is an error (SNAP013, §4). The builder method throws `SnapshotConfigurationException`.
- A project with one target framework gets the part too. The name then depends only on the option, and a second target framework does not rename the files of the first.
- Without the option, two target frameworks can fail on one snapshot with different content. Each test result is correct, and each failure message has its own diff (§9).
  - Both processes move their temp file to the same received file (§8). The file has the content of the process that finished last.
  - With `--snapit-accept` (§8), the expected file has the content of the process that finished last. The other target framework fails on the next run. That failure shows that the snapshot needs the option.

#### Operating system and architecture

- SnapIt reads both when the test runs, because one build can run on several machines.
- The operating system comes from `OperatingSystem.IsWindows()`, `IsLinux()` and `IsMacOS()`. On another operating system, a snapshot with `PerOperatingSystem` throws `SnapshotConfigurationException`. SnapIt does not guess a name.
- The architecture comes from `RuntimeInformation.ProcessArchitecture`. It is the architecture of the test process. An x64 process on an Arm64 machine uses the `x64` files.
- Neither needs reflection, so both work under NativeAOT. The NativeAOT smoke test has a snapshot for each.

#### Collisions

- SNAP007 (§4) compares the parts that are known at compile time: the options of the attributes and the `Per...` calls in the chain of the `Snap` call. Two calls with the same name and different options use different files, so they do not collide.
- A `Per...` call with a value that is not a constant is only known at run time. SNAP007 leaves that `Snap` call out, and the run-time registry (§8) checks it.
- SNAP003 (§4) ignores the options. Two `Snap` calls in one test method need `WithCaseName` or `WithName`, also when their options differ.

## 8. Comparison flow

1. SnapIt runs the pipeline and compares. There are two paths, with the same normalization, result, message and received file. Equivalence tests check this.
   - In memory: synchronous sources, and asynchronous sources that `Split`, `FromIndex`/`ToIndex` or `Replace`/`ScrubGuids`/`ScrubDateTimes` read whole.
     - SnapIt compares the content with the expected file block by block. The expected file is never in memory as a whole, and a match allocates almost nothing whatever the size of the content.
     - The result is the same as normalizing both sides (§7.3), dropping one final `\n` from each and comparing them whole.
     - A byte order mark in the expected file selects its encoding (UTF-8, UTF-16 or UTF-32). Without one the file is UTF-8.
     - SnapIt works out the line and column of the first difference only on a mismatch, so a match does not pay for them.
     - Line mode does not join the kept lines in memory. Each kept line goes to the comparison as the pipeline produces it. So the user's predicates and evaluators run once for each line.
     - `SnapLines` does not join its elements and split them again. That would drop an empty last element, and `["a", ""]` would pass where `["a"]` is expected.
   - Streamed: asynchronous sources otherwise (§6.1). SnapIt compares each chunk as it arrives and then forgets it, so memory stays bounded.
     - The input may be enumerable only once, so SnapIt cannot read it again to write the received file. Up to the first difference, the content equals the start of the expected file. So SnapIt copies that part from the expected file and then writes the rest of the input. A lone surrogate in that part is copied as the U+FFFD of the expected file, which is also what the encoder would write for it (§7.3).
     - Without an expected file, all content goes to the received file from the first chunk.
   - A match creates no file on either path. A temp file alone costs about 0.45 ms (see "Measurements").
   - SnapIt writes the received content to a unique temp file in the test output directory (`{AppContext.BaseDirectory}/snapit/{guid}.tmp`), only on a mismatch or when there is no expected file. So tests that run at the same time never share an open file. TUnit runs tests in parallel by default, and a multi-targeted test project runs one process for each target framework. A killed test process leaves nothing next to the source code, and `dotnet clean` removes leftovers. When the output and the snapshots are on different volumes, the move becomes a copy and delete, which still works.
2. Result:
   - No expected file: SnapIt moves the temp file to the received file, replacing it, and throws `SnapshotMismatchException`. It retries the move briefly when another run replaces the file at the same moment.
   - Content differs: the same.
   - Content matches: SnapIt deletes any received file left by an earlier run. The test passes.
   - File system calls are the whole cost of a small matching snapshot (about 35 to 80 µs each on Windows, against a few µs for the comparison). So a match makes as few as possible:
     - SnapIt checks the root directory once for each run, not once for each snapshot.
     - It only creates the snapshot directory when it writes a received file. A match needs no directory, because the expected file was just read from it.
     - It opens the expected file without asking first if the file exists. A missing file shows as a failed open, which SnapIt catches. That only happens on the path that fails with `SnapshotMismatchException`.
     - It lists the received files left by an earlier run once for each snapshot directory, on the first snapshot there. Later, it only deletes a received file that is in that list or that this run wrote. Another process can write a received file into the directory during the run, for example another target framework of the same test project. A match in this process does not delete that file, because it belongs to the result of the other process.
   - Three failures delete the temp file and any older received file:
     - A line-mode filter error.
     - An exception in a line-mode predicate or evaluator.
     - An exception while reading, also a cancellation.
   - A whole-mode filter error on content that is in memory fails before SnapIt touches any file. A string marker that is not found in a streamed source does the same as a line-mode error (§6.1).
   - Binary snapshots (§6.4) use the same two paths and the same results, on bytes, without decoding or normalization. A match creates no file and allocates nothing that grows with the content. Equivalence tests check that both paths give the same result, message and received file.
3. To accept a snapshot, run `snapit accept` (§11), rename the received file to expected by hand, or let the test run accept it (below).

### Accepting during the test run

A test run can accept every snapshot that differs or has no expected file, in one step:

| Switch | How |
| --- | --- |
| `--snapit-accept` | An option of the test application: `dotnet test --snapit-accept`, or `MyTests.exe --snapit-accept` |
| `SNAPIT_ACCEPT` | An environment variable with the value `1` or `true` (ignoring case) |

- With the switch on, a snapshot that would fail writes its content to the expected file instead of the received file and deletes an older received file. The test passes. The file has the same content that the received file would have. So a line-mode snapshot ends with a newline (§6.2) even when the file it replaces did not. Review the change with `git diff` afterwards.
- Nothing else changes: a snapshot that matches does the same as without the switch, and a filter error (§6) still fails.
- On a CI server SnapIt ignores the switch, and the failure message says so. A run that accepts everything can never fail, which is never wanted there. SnapIt recognizes a CI server by the environment variable `CI` or `TF_BUILD` with the value `1` or `true`.
- There is no switch on a single call (`.AutoAccept()`), because it is easy to commit by mistake.
- The option does not make the core depend on Microsoft.Testing.Platform. The generator emits the extension into the test assembly, which references the platform anyway. It reads test arguments from the test framework in the same way (§4).
  - The extension reads the parsed options of the platform, so an option in a response file (`MyTests.exe @args.rsp`) works too.
  - The generator only emits the extension when the compilation references Microsoft.Testing.Platform. Set `SnapItTestingPlatformExtension=false` to disable its registration, for a project with its own entry point that does not call `SelfRegisteredExtensions`.
  - xUnit v3: `dotnet test --snapit-accept` works, because it starts the test application on the platform. Running the test executable directly starts xUnit's own console runner unless the project sets `UseMicrosoftTestingPlatformRunner`. That runner knows no platform options and rejects `--snapit-accept`. `SNAPIT_ACCEPT` works in both cases.
- The four integration test projects and the NativeAOT smoke test verified the option, given directly and in a response file.

### Tracking the snapshots that a run uses

`snapit orphans` (§11.6) finds expected files that no test uses. For that it must know which snapshots a test run used. A test run records them when a switch is on:

| Switch | How |
| --- | --- |
| `--snapit-track` | An option of the test application, with the same rules as `--snapit-accept` |
| `SNAPIT_TRACK` | An environment variable with the value `1` or `true` (ignoring case) |

- The run decides which files are in use, not the compiler. Only the run knows the argument values of a parameterized test, and a name from `WithCaseName` or `WithName` that is not a constant. So only the run can find the file of a case that no longer exists.
- The record has each test project of the process: its directory, the target framework of the build, and every target framework of the project. `build/SnapIt.targets` copies the MSBuild property `TargetFrameworks` to a property with commas, `_SnapItTargetFrameworkList`, and makes that one visible to the generator. It copies `SnapItProjectTargetFrameworks` in its place when a project sets that property (§11.6). The compiler reads such properties from a file in which a semicolon starts a comment, so the list would stop after its first entry. The tool needs it to see that the record of a target framework is missing (§11.6).
- With the switch on, SnapIt records each snapshot that runs: its directory, its name, its name without the `Per...` parts (§7.4), which `Per...` options it has, and its extension. It records a snapshot that fails too.
- Without the switch, a snapshot pays for one read of a field.
- The test run only records. It does not report, delete or fail. A wrong result would delete an expected file that a test still uses, so the tool reports and a person decides.
- The process writes the record when it ends (`AppDomain.ProcessExit`), to `{AppContext.BaseDirectory}/snapit/tracked.json`. It writes a temp file first and then moves it.
  - This is one path for every test platform. It needs no hook of Microsoft.Testing.Platform, so VSTest and NativeAOT work the same way.
  - Each target framework and each build configuration has its own output directory. So the test processes of one `dotnet test` run do not share a file. A new run that compares at least one snapshot replaces the file, and `dotnet clean` removes it.
  - A process that ran no snapshot writes nothing, and an earlier record stays. A test host controller of the platform loads the test assembly too, for example with `--coverage`, and it ends after the process that ran the tests. Without this rule, its empty record would replace the real one.
  - A process that is killed writes no record. The record of an earlier run stays.
  - If the write fails, the process writes a message to standard error. It catches every exception there, because an exception at the end of the process would change its exit code. The test results do not change.
- One process cannot judge alone. A `net11.0` process does not use the `*.net10.0.expected.txt` files, and it does not know the other test projects. So the tool reads the records of all processes together.
- The call sites: the generator emits `SnapIt.CallSites.g.cs` with a module initializer. The initializer gives the core the project directory, the target frameworks and a delegate. The delegate returns the snapshot directory and the start of the file name of each intercepted call.
  - The core cannot find generated types by reflection under NativeAOT, so generated code registers itself.
  - The core only calls the delegate when it writes the record. A run without the switch pays for one delegate.
  - The start of the name is the part that is known at compile time: `{ClassName}.{MethodName}`, with the case name when `WithCaseName` gets a constant, or the constant of `WithName`. Argument values are not part of it.
  - A call with a `WithName` that is not a constant has no entry.
  - The list has no source positions. An edit that only moves a call does not emit the file again.
  - The tool uses the list for the files of a test that did not run (§11.6).
- The record is JSON with a `version` number. The format is not a stable interface and can change in any version. The core and the tool share one source file for it, `TrackingManifest.cs`, which the tool compiles into itself (§11.4).
- Checked by hand on 2026-12-12: the four test frameworks on Microsoft.Testing.Platform with the variable, TUnit and xUnit v3 with the option, NUnit on VSTest with the variable, and the NativeAOT smoke test with the option.
- CI runs the tests with `SNAPIT_TRACK=1` and then runs `snapit orphans --strict`. So an orphaned file in this repository fails the build. A record that is too old or missing fails it too (§11.6).

### Measurements

A small console program that is not in the repository produced these numbers. It ran a Release build on `net10.0`, Windows 11 and a local SSD, and called `SnapFactory` directly. Each result is a median after 3 warm-up runs.

- Last complete run (2026-12-05). "Before" is commit `ba90bed`, which read the expected file with `File.ReadAllText` and wrote every chunk of a streamed source to a temp file. Median ms for each snapshot, before → after:

  | Case | 1K | 64K | 1M | 10M | Allocated for 10M |
  | --- | --- | --- | --- | --- | --- |
  | `Snap(string)`, match | 0.296 → 0.084 | 0.435 → 0.118 | 2.47 → 0.42 | 34.6 → 5.15 | 39 MB → 1 KB |
  | `Snap(string)` with CRLF, match | 0.286 → 0.088 | 0.449 → 0.306 | 3.24 → 0.67 | 36.9 → 7.55 | 77 MB → 1 KB |
  | `Split()`, match | 0.295 → 0.087 | 0.501 → 0.414 | 3.50 → 1.12 | 51.4 → 12.6 | 78 MB → 1 KB |
  | `Snap(Stream)`, match | 0.989 → 0.090 | 1.601 → 0.121 | 9.71 → 0.48 | 86.8 → 5.36 | 22 KB → 5 KB |
  | `SnapBinary(span)`, match | 0.272 → 0.079 | 0.276 → 0.084 | 0.49 → 0.22 | 3.68 → 2.35 | 9.8 MB → 1 KB |
  | `Snap(string)`, mismatch | 1.864 → 1.713 | 2.340 → 2.207 | 7.24 → 6.38 | 58.9 → 41.9 | 39 MB → 16 KB |

  A mismatch still writes a temp file and moves it, so a small mismatch is no faster.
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

  What remains of a small match, about 0.08 ms, is almost all the 75 µs of opening and reading the expected file.
- JSON input (§5.1), median for each call, same process, warmed up:

  | Size | `MemoryStream` + `GetString` | `PooledBufferWriter` + `GetString` | Serializing only | `GetString` only |
  | --- | --- | --- | --- | --- |
  | 1K | 4.4 µs (7.8 KB) | 3.8 µs (2.1 KB) | 3.3 µs | 0.1 µs |
  | 64K | 283 µs (441 KB) | 128 µs (136 KB) | 88 µs | 35 µs |
  | 1M | 2,568 µs (7,422 KB) | 1,812 µs (2,158 KB) | 1,430 µs | 212 µs |

- Stream chunks of 32K instead of 4096 chars made no difference, because the time is in the comparison. So the chunk size stays 4096.
- Limits of these numbers:
  - Three warm-up runs are not enough for cases that loop over every line or element (CRLF content, `Split()`, JSON). Their 64K column measures code that the runtime is still tiering up. Do not compare absolute values from different runs. Before any further performance work, use a larger warm-up or BenchmarkDotNet.
  - The program only ran on Windows. File system calls usually cost much less on Linux and macOS, so the gain from fewer calls is smaller there.

### Snapshots that share a file

Two snapshots that use the same file overwrite each other. SnapIt finds them as early as possible:

| When | Check | Finds |
| --- | --- | --- |
| Compile time | SNAP003 | Several unnamed `Snap` calls in one test method |
| Compile time | SNAP007 | Calls with the same directory, compile-time name and `Per...` options (§7.4) (same class name in other namespaces, overloads, equal constant names, names that differ only in case) |
| Compile time | SNAP008 | Parameter types whose values all format as the type name |
| Run time | Name registry | Different raw names that give the same file: characters replaced with `_` (`"a b"` and `"a/b"`), values cut at 50 chars, or names that differ only in case |

- The run-time registry maps each snapshot file (case-insensitive, on every OS) to its raw name: the name before characters were replaced and values were cut. A second snapshot with the same file but a different raw name throws `SnapshotConfigurationException`. The message suggests `WithCaseName`/`WithName`.
- With `WithCaseName`, the raw name also contains the original parameter part next to the case name: the argument values before cutting and replacing. So two cases with different argument values but the same case name throw, even when the name is not a constant. (SNAP011 only catches constants.)
- The registry only lives in memory for one run and does not compare with earlier runs. If an argument value changes and the case name stays, that is not an error. SnapIt compares the snapshot with the existing expected file as usual.
- The check is deterministic: the result is the same if the two tests run at the same time or not.
- Running the same snapshot again (a TUnit retry or repeat, or two equal argument rows) has the same raw name and is not an error. This is why the registry compares names, not "the current test": TUnit retries reuse the test context.
- Not found: `Snap` in a loop without names, two non-constant `WithName` values that are equal, and parameter values whose own `ToString()` returns the same text. The last one includes a non-constant `WithCaseName` that gives the same name to cases whose parameter types do not override `ToString()` (SNAP008). Their original parameter parts are all the type name, so the raw names match. These snapshots compare against the same expected file: different content fails as a mismatch, and the same content does no harm.

## 9. Exception hierarchy

```text
SnapItException                    C# 15 closed class
├─ SnapshotMismatchException       content differs / expected file missing
├─ SnapshotFilterException         From/To marker not found, or index is -1
└─ SnapshotConfigurationException  snapshot directory not found, test argument values missing, etc.
```

`SnapItException` uses the C# 15 `closed` modifier: only SnapIt can derive from it, and a `switch` over its three direct descendants is exhaustive without a default arm. The compiler needs `System.Runtime.CompilerServices.IsClosedTypeAttribute`, which ships in the .NET 11 runtime. For the `net10.0` build, [PolySharp](https://github.com/Sergio0694/PolySharp) generates it as an internal polyfill (a private, build-time-only dependency).

The failure message includes:

- The full paths of the received and expected files
- The first difference: line and column
- Without an expected file, the first line is `Snapshot expected file not found: <name>`, and there is no line for a first difference
- The diff of a text or JSON snapshot (below)
- A final hint line, so users and AI agents know the next step:
  - When the message has the complete diff: ``Run `snapit accept "<received path>"` to accept it.``
  - Otherwise: ``Run `snapit diff "<received path>"` to see the full diff, and `snapit accept "<received path>"` to accept it.``

```text
Snapshot mismatch: MyTest.Method
  expected: <path>.expected.txt
  received: <path>.received.txt
  first difference at line 2, column 1
@@ -1,3 +1,3 @@
 a
-b
+x
 c
Run `snapit accept "<path>.received.txt"` to accept it.
```

The diff is for a reader who only has the message. One such reader is someone who reads a CI log, where the received file is on another machine. Another is an AI agent, which then needs no extra step to see what changed.

- The format is that of `snapit diff` (§11.2) without the file header and without color: unified diff hunks with 3 lines of context.
- At most 60 lines are shown. The diff is cut there, also inside a hunk, and a line such as `... 240 more lines` follows.
- A snapshot without an expected file shows its content as added lines, with the same limit. Empty content shows no diff.
- There is no diff when a file is larger than 1 MB. SnapIt reads both files again from disk to make the diff, and 60 lines are not worth that for a large file. The line and column are still there.
- There is no diff when the files cannot be read again, for example because another process holds one. The failure is still a `SnapshotMismatchException`, and the message does not mention the diff.
- SnapIt makes the diff from its temp file, before it moves that file to the received file (§8). Another process can replace the received file at any moment (§7.4), and a diff from that file could then show the content of the other process.
- The line with the first difference stays next to the diff. It is the only place with a column, and a diff does not show a difference in white space at the end of a line.
- There is no setting for the diff. A global setting could make parallel tests affect each other (§6.3), and the limit of 60 lines covers the worst case.
- The text of a message is not a stable interface and can change in any version. Code must not parse it.

A `SnapshotFilterException` has the same shape, with the snapshot name first and the step that failed on the second line:

```text
Snapshot filter failed: MyTest.Method
  From: the marker "x" was not found
```

For a binary snapshot (§6.4) the first difference is a byte offset in hexadecimal instead of a line and column. The message also gives the length of both sides. It has no diff or hex dump, so the hint always names `snapit diff`:

```text
Snapshot mismatch: MyTest.Wire
  expected: <path>.expected.bin (128 bytes)
  received: <path>.received.bin (131 bytes)
  first difference at offset 0x2A
Run `snapit diff "<path>.received.bin"` to see the full diff.
```

## 10. Examples

Usage examples are in the [README](../../README.md). The `SnapIt.*.IntegrationTests` projects have one working test for each feature.

## 11. CLI tool: SnapIt.Tool

The tool reads received and expected files: `.txt`, the `.json` files of `SnapJson`, the `.bin` files of binary snapshots, and files with an extension from `WithExtension` (§7.1). It shows the differences to users or AI agents. JSON snapshots are text, so the tool finds, diffs and accepts them the same way as `.txt` files.

### 11.1 Commands

| Command | Description |
| --- | --- |
| `snapit diff [--filter <pattern>] [path...]` | Shows the differences |
| `snapit accept [--filter <pattern>] [path...]` | Renames received files to expected, overwriting the existing expected files |
| `snapit orphans [--delete] [--strict] [path...]` | Lists the expected files that no test uses, or deletes them (§11.6) |

The rest of this section is about `diff` and `accept`.

- Each `path` can be a directory or a single file (received or expected). Without a path, the tool uses the current directory.
- Several paths give the snapshots of all of them. The tool handles a snapshot that two paths both reach once (it compares paths ignoring case, as the run-time registry does, §8). This is also how a glob works in bash: the shell turns `*.received.txt` into several paths.
- `--filter <pattern>` keeps the snapshots whose name matches the pattern. It is the way to select by name in PowerShell, which does not expand a glob for a program.
  - The name is the file name without `.received` and the extension, for example `OrderTests.Discount@level=gold`.
  - `*` matches any number of characters and `?` matches one. The pattern must match the whole name, ignoring case: `OrderTests` matches nothing, `OrderTests.*` matches every snapshot of the class.
  - It applies to every path, also to a single file. The option can come before or after the paths, and only once.
  - There is no `**`: a directory is already searched recursively, and a full glob would need another package.
- A snapshot file is a file whose name ends in `.received.<extension>` or `.expected.<extension>`, where the extension is letters and digits. The tool does not keep a list of extensions, because `WithExtension` allows any (§7.1).
- For a directory, the tool finds received files recursively, except in `bin/` and `obj/`. It pairs each with the expected file that has the same name and extension. It handles the files in the order of their paths (ordinal).
- For a single file, the name says which snapshot is meant. The file itself does not have to exist. So `snapit diff "<received path>"` from a failure message (§9) still works after the test passed and the received file is gone. It then reports that there are no received files. A path that is not a directory and is not the name of a snapshot file is a usage error.
- Text or binary: an extension from `WithExtension` does not say which of the two a snapshot is, so the tool looks at the content.
  - `.txt` and `.json` are always text, and `.bin` is always binary.
  - For any other extension, the tool reads the first 8000 bytes of the received and the expected file. A NUL byte in either makes the snapshot binary. This is the rule that git uses.
  - A wrong guess does little harm: a binary file without a NUL byte gets a text diff, and `accept` does not depend on the guess. The core never guesses, because the entry point says what the snapshot is.
- No received files: prints `No received files found.`
- `accept` prints `accepted: <expected path>` for each file.
- `--help` or `-h` anywhere on the command line prints the usage and exits with 0. No command, an unknown command, an unknown option (anything else that starts with `-`), `--filter` without a pattern or `--filter` twice is a usage error.
- The tool parses command-line arguments by hand. Switch to System.CommandLine when options grow.
- The logic does not use the console or process state, so the tests call it directly.

### 11.2 Diff output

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

- Color: the tool uses color when it writes to a terminal. It uses none when output is redirected to a file or pipe, or when `NO_COLOR` is set to a non-empty value. The header is bold, `@@` lines are cyan, removed lines red and added lines green.
- The tool writes output as UTF-8.
- Comparison semantics match the core (§7.3): newlines are normalized to `\n` and the final newline is ignored.
- No expected file: the tool shows the whole received file as added lines, and the expected line of the header ends with `(new snapshot)`.
- Received and expected are the same: `identical` follows the header.
- There is no character-level highlighting within a line.
- The tool finds, pairs and accepts binary snapshots (§6.4) the same way. `snapit diff` shows the length of both files and a hex dump from each side. The dump has the 16-byte row with the first different offset and the rows before and after it. It is not a full binary diff. A side that has no bytes shows `(empty)`. A new binary snapshot shows only the header.

  ```text
  --- expected: <path>.expected.bin (40 bytes)
  +++ received: <path>.received.bin (40 bytes)
  first difference at offset 0x12
  expected:
    00000010  10 11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F  |................|
  received:
    00000010  10 11 FF 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F  |................|
  ```

  (The example leaves out the rows before and after.)

### 11.3 Exit codes

| Code | Meaning |
| --- | --- |
| `0` | `diff`: no differences, or no received files found. `accept`: done, also when there was nothing to accept. `orphans`: no orphaned files, or `--delete` deleted all of them |
| `1` | `diff`: differences found (including new snapshots). `orphans`: orphaned files are left on disk |
| `2` | Usage error or IO error. `orphans`: also when there is no record that the tool can use, and for `--delete` or `--strict` with a record that is too old or missing. The message goes to standard error |

### 11.4 Diff algorithm

- The diff is a line-based Myers diff in the core `SnapIt` library. It has no external dependencies and is AOT-safe.
- The diff types are `internal`, so every public type of the `SnapIt` package is about writing tests. The tool does not reference the core project. It compiles the source files it needs into itself with `<Compile Include="..." />`. So the core needs no `InternalsVisibleTo`, and the tool ships no `SnapIt.dll`.
- The diff splits lines the way line mode does, so its result follows §7.3.
- The diff sets aside the lines that are equal at the start and at the end, and Myers only runs on the part between them. A snapshot usually differs in a few lines, so large files stay cheap.
- It is the basic O(ND) algorithm. Its memory grows with the square of the number of differences, so the search has a limit of 1000 changed lines (about 4 MB).
  - Above the limit, the diff shows the part between the equal start and the equal end as one block: every expected line removed, then every received line added. That is still a correct diff, but not the shortest one. Nobody reads the shortest diff of two files that differ in more than 1000 lines.
  - Without the limit, two files of 20,000 lines with no line in common would need several GB.
  - The limit is the same in the tool and in the failure message (§9). The linear-space variant is not needed.

### 11.5 Packaging

- The tool targets `net11.0` only, and so does `SnapIt.Tool.Tests`, which references it.
- The tool is a NativeAOT dotnet tool with one package for each RID (`win-x64`, `linux-x64`, `osx-arm64`) and `any` as the CoreCLR fallback. A machine without the .NET 11 runtime can still run the NativeAOT packages. Only the `any` fallback needs the runtime.
- `InvariantGlobalization=true`: the tool only uses ordinal string operations.
- A NativeAOT package must be packed on the OS of its RID. So `publish.yml` packs the three packages in a matrix of Linux, Windows and macOS jobs. The Linux job also packs the library, the top-level tool package and the `any` fallback.
- The top-level package holds no program, only the list of the four RID packages. So the publish order is: push every RID-specific package first, and the top-level package last.
- The tool and the SnapIt library have the same version. Nerdbank.GitVersioning reads it from `version.json` for both projects.

### 11.6 Orphaned expected files

`snapit orphans [--delete] [--strict] [path...]` lists the expected files that no snapshot of a tracked test run used (§8). With `--delete` it deletes them.

- Each `path` is a directory. The default is the current directory. The command has no `--filter`.
- The tool reads every `snapit/tracked.json` under the paths, also in `bin/` and `obj/`. It uses all of them together.
- Without a record, the tool stops with exit code 2 and judges nothing. It does the same for a record with a `version` that it does not know. The tool and the library are installed separately, and a wrong guess would list files that are in use.
- A record is too old when a `.dll` or `.exe` file in the same output directory is newer, because a build after the tracked run can add or remove tests.
  - A test that was deleted is still in the call sites of the record, so its files are not checked.
  - A test that was added is not in the record. Its expected file is orphaned, which is wrong.
  - Without `--delete` and `--strict`, the tool prints a warning and still uses the record. A wrong line in a list does no harm.
  - With `--delete`, the tool stops with exit code 2 before it deletes a file. One record that is too old is enough.
  - With `--strict`, the tool stops with exit code 2 too.
- Where the tool looks for expected files:
  - In each project directory of a record, recursively, except in `bin/` and `obj/`. So it also finds files in a directory that no snapshot uses any more.
  - In each snapshot directory of a record, without its subdirectories. This adds the directories outside the project directories.
  - It does not search a test project that has no record. This includes a subdirectory of a project directory that has a project file (`*.*proj`) and no record.
  - An expected file is a file whose name ends in `.expected.<extension>`, where the extension is letters and digits. A file from another tool with such a name counts too.
- Each expected file gets the first kind that fits:

  | Kind | Condition | Output |
  | --- | --- | --- |
  | Used | A recorded snapshot has the directory, the name and the extension of the file | None |
  | Another environment | A recorded snapshot in the directory has the extension and a `Per...` option. The file name is the name of that snapshot with other values for the `Per...` parts | Counted |
  | The test did not run | The file name starts with a call site of the directory, and no recorded snapshot belongs to that call site | Counted |
  | Changed after the tracked run | None of the kinds above fits, and the file is newer than every record that knows its directory | Counted |
  | Orphaned | Every other file | `orphaned: <path>`, or `orphaned, delete manually: <path>` |

  - All comparisons ignore case, as the run-time registry does (§8).
  - A name starts with a call site when it is the call site, or the call site followed by `@` or `.`.
  - A recorded snapshot belongs to the longest call site that its name starts with. So a snapshot `A.B@first` does not show that the call `A.B` ran.
  - The tool reads the `Per...` parts from the end of the name (§7.4). The architecture is letters and digits. The operating system is `windows`, `linux` or `macos`. The target framework starts with `net`.
  - When a snapshot loses a `Per...` option, its old files are orphaned, because the recorded snapshot no longer has the option. When a snapshot gets one, the file without the part is orphaned.
  - A file with the name of a recorded snapshot and another extension is orphaned. A name belongs to one snapshot (§4).
  - A record knows a directory when the directory is in one of its project directories, or when one of its snapshots or call sites names it.
  - A file that is newer than every such record can belong to a test that was added after the last tracked run. The check for a record that is too old does not find this case when the only record is in the output directory of another build configuration, where the assembly was not built again.
  - The newest record is the limit, not the oldest. A record that is not too old has every test of its build. So an old record of another configuration does not hide the orphaned files that a new record shows.
- A project needs the record of each of its target frameworks. A test can exist in one target framework only (`#if`), and it is then in the record of that one only.
  - Each record names the target framework of its build and all target frameworks of the project (§8). The tool compares them for each project directory, ignoring case.
  - When one is missing, the tool prints a warning with the project and the target frameworks. `--delete` stops with exit code 2 before it deletes a file, as for a record that is too old. `--strict` stops too.
  - The newest record of a project says which target frameworks the project has. An old record in another output directory can name one that the project no longer has.
  - A record of a build without MSBuild has no target frameworks and asks for none.
  - A project sets the MSBuild property `SnapItProjectTargetFrameworks` when its tests do not run on every value of `TargetFrameworks`. The value has semicolons, like `TargetFrameworks`, and it replaces that list. Two examples: a `Directory.Build.props` file sets `TargetFrameworks` and the project sets one `TargetFramework`, or a shared project with `Snap` calls has more target frameworks than the test projects that use it.
  - The check does not look at the build configuration. An old record of the missing target framework in another configuration satisfies it.
- The tool can delete an orphaned file when both of these are true. It lists every other orphaned file with `orphaned, delete manually:`, also with `--delete`.
  - The file is in a project directory of a record. A snapshot directory outside the projects can also hold the snapshots of a test project that has no record, and the tool does not know that project.
  - A snapshot or a call site of a record names the directory of the file. A directory that no snapshot uses can hold files from another tool, for example a fixture `order.expected.json` that a test reads. It can also hold the files of a test class that was moved, and the tool cannot tell the two apart.
- Known limits:
  - The check for a record that is too old only reads `.dll` and `.exe` files. A NativeAOT executable on Linux and macOS has no extension, so the check does not see it.
  - A test that only exists in one build configuration (`#if DEBUG`) is not in the record of another one. The tool cannot list the configurations of a project.
  - A second test project without a record that puts its snapshots in a directory inside a tracked project directory.
  - A file from another tool in a directory that a snapshot uses.
  - A run that is not complete. When a parameterized test ran, the files of its cases that did not reach `Snap` are orphaned. The causes are a filter that runs only some cases, a case that fails or is skipped before the call, a run that stops early, and a retry that runs only the failed tests and replaces the record. The extension cannot see the filter of every test framework. So the rule is to use the record of a complete run in which every test passes.
  - A call with a `WithName` that is not a constant has no call site (§8). When it does not run, its files are orphaned.
  - A call site `A.B` that did not run also covers a file `A.B.C` of a test that is gone. That file is not checked until the test of `A.B` runs.
- The output ends with `No orphaned expected files.` or the number of orphaned files. Then one line follows for the files to delete manually and for each of the three counted kinds, when the number is not zero.
- A file that is not checked does not change the exit code (§11.3).
- `--strict` makes an error of the two warnings: a record that is too old, and a missing record of a target framework. The tool stops with exit code 2 at the first one and lists no file. `--strict` alone deletes nothing.
  - It is for a CI server, which only reads the exit code. Without the option, a build passes with a record that is not complete.
  - The three counted kinds do not stop it. A project with `PerOperatingSystem` has files for another environment on every machine, and a skipped test has a file of a test that did not run.
  - `--delete` already stops for both warnings, so `--strict` changes nothing with it.
- `--delete` deletes each orphaned file that the tool can delete and prints `deleted: <path>`. The summary line is then the number of deleted files. It never deletes a file of the three counted kinds.
  - The tool does not ask before it deletes. The option is the confirmation, and git has the files that are committed.
  - It reads every record before it deletes the first file. So a record that it cannot use, or one that is too old, stops the command while all files are still there.
  - It leaves a directory that is empty afterwards.
  - Exit code 0 when no orphaned file is left. Exit code 1 when a file to delete manually is left. An IO error stops the command with exit code 2. The files that it deleted before the error stay deleted.
