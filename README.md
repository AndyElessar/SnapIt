# SnapIt

SnapIt is a snapshot testing library for C#. A test passes a value to `Snap(...)`. SnapIt compares the value with a file next to the test, and the test fails when they differ.

```csharp
public class OrderTests
{
    [Test]
    public Task Summary() => Snap(CreateOrder().ToSummary());
}
```

- One package, `SnapIt`, for TUnit, MSTest, NUnit and xUnit v3.
- File names come from the test class, the test method and the test's arguments. A source generator works them out at compile time. SnapIt uses no reflection and no stack traces to find them.
- Tests can run in parallel. Two tests never write to the same open file.
- Compatible with NativeAOT, and no third-party dependencies.
- Snapshot files are plain UTF-8 text files that read well in a code review.

## Requirements

| Item | Requirement |
| --- | --- |
| Target framework of the test project | `net10.0` or `net11.0` |
| .NET SDK | 10.0.100 or later |
| Test framework | TUnit, MSTest 4.2 or later, NUnit, or xUnit v3 |
| Test platform | Microsoft.Testing.Platform or VSTest. The options `--snapit-accept` and `--snapit-track` need Microsoft.Testing.Platform. With VSTest, use `SNAPIT_ACCEPT=1` and `SNAPIT_TRACK=1` |

## Install

```shell
dotnet add package SnapIt
dotnet tool install -g SnapIt.Tool
```

The package adds `using static SnapIt.Snapshot;` to the project, so `Snap(...)` needs no `using`. Set `<SnapItImplicitUsings>false</SnapItImplicitUsings>` in the project file to turn this off. Types such as `Line` and `Replacement` need `using SnapIt;`.

`SnapIt.Tool` is the [`snapit` command](#the-snapit-tool) that shows and accepts snapshots. It is optional: you can also rename the files by hand.

## The first snapshot

1. Write a test that returns the result of `Snap(...)`:

   ```csharp
   [Test]
   public Task Summary() => Snap(CreateOrder().ToSummary());
   ```

   In an `async` test, await it: `await Snap(...);`.

2. Run the test. There is no expected file yet, so it fails and writes `OrderTests.Summary.received.txt` next to `OrderTests.cs`:

   ```text
   Snapshot expected file not found: OrderTests.Summary
     expected: C:\src\Shop.Tests\OrderTests.Summary.expected.txt
     received: C:\src\Shop.Tests\OrderTests.Summary.received.txt
   @@ -0,0 +1,3 @@
   +Order 1001
   +Items: 2
   +Total: 40.00
   Run `snapit accept "C:\src\Shop.Tests\OrderTests.Summary.received.txt"` to accept it.
   ```

3. Read the content in the message. When it is right, run the `snapit accept` command from the message. This renames the received file to `OrderTests.Summary.expected.txt`.

4. Commit the expected file. From now on the test passes while the content is the same, and fails with a diff when it is not:

   ```text
   Snapshot mismatch: OrderTests.Summary
     expected: C:\src\Shop.Tests\OrderTests.Summary.expected.txt
     received: C:\src\Shop.Tests\OrderTests.Summary.received.txt
     first difference at line 3, column 9
   @@ -1,3 +1,3 @@
    Order 1001
    Items: 2
   -Total: 40.00
   +Total: 45.00
   Run `snapit accept "C:\src\Shop.Tests\OrderTests.Summary.received.txt"` to accept it.
   ```

   The message shows at most 60 lines of the diff, and no diff for a file larger than 1 MB. It then names `snapit diff`, which shows all of it.

`Snap(...)` only compares when the test returns or awaits its result. A call that throws the result away is a compile error (SNAP009).

SnapIt does not compare line endings: `\r\n`, `\r` and `\n` are the same. It also ignores one newline at the end of the content.

### Accept during the test run

To accept every snapshot that differs or has no expected file in one step, run the tests with `--snapit-accept`:

```shell
dotnet test --snapit-accept
```

The tests then write the expected files and pass. Review the changes with `git diff` before you commit them. The environment variable `SNAPIT_ACCEPT=1` does the same.

- SnapIt ignores the switch on a CI server (when `CI` or `TF_BUILD` is set), so a build there can still fail.
- The option belongs to Microsoft.Testing.Platform. With VSTest, use `SNAPIT_ACCEPT=1`.
- With xUnit v3, the option works with `dotnet test`. If you run the test executable directly, use `SNAPIT_ACCEPT=1`.

### Git

Add the received files to `.gitignore`, and mark binary snapshots as binary in `.gitattributes`, so git never changes their bytes:

```gitignore
*.received.*
```

```gitattributes
*.expected.bin binary
# One line for each extension that a binary snapshot gets from WithExtension
*.expected.msgpack binary
```

If a tool formats the JSON files of your repository (Prettier, for example), tell it to ignore `*.expected.json`. A formatter can put a short array on one line, and then the snapshot no longer matches.

## File names and location

The default name is `{ClassName}.{MethodName}`, followed by the arguments of a parameterized test:

| Test | File |
| --- | --- |
| `OrderTests.Summary()` | `OrderTests.Summary.expected.txt` |
| `OrderTests.Discount("gold")` with parameter `level` | `OrderTests.Discount@level=gold.expected.txt` |
| `OrderTests.Mixed(2.5, "a/b")` with parameters `number`, `text` | `OrderTests.Mixed@number=2.5@text=a_b.expected.txt` |
| `Shared()` in `BaseTests`, run by the subclasses `FirstTests` and `SecondTests` | `BaseTests.Shared.expected.txt` for both |

Names only use characters that need no quoting in PowerShell or bash: letters and digits of any language, and `. _ - + = @`. Other characters in a value become `_`, and a value is cut at 50 characters.

A test that a class inherits uses the name of the class that declares it, so all subclasses compare with one file. For one file for each subclass, add the class name: `Snap(value).WithCaseName(GetType().Name)`.

```csharp
[Test]
[Arguments(1)]
public async Task Ship(int id)
{
    Order order = Create(id);
    await Snap(order).WithCaseName($"before_{id}");   // OrderTests.Ship@before_1.expected.txt
    order.Ship();
    await Snap(order).WithCaseName($"after_{id}");    // OrderTests.Ship@after_1.expected.txt
}
```

- `WithCaseName(name)` replaces the argument part. Use it for several snapshots in one test, and for arguments that are long or do not format well. In a parameterized test, build the name from the arguments, so each case keeps its own file.
- `WithName(name)` replaces the `{ClassName}.{MethodName}` part. You need it when you call `Snap` outside a test method, for example in a shared helper. The name must be different for each test that calls the helper, or the tests compare with the same file:

  ```csharp
  static Task Verify(Order order, [CallerMemberName] string test = "") =>
      Snap(order.ToString()).WithName($"Orders.{test}");
  ```

  `[CallerMemberName]` gives the name of the test method only. When test classes with the same method names share the helper, the prefix must tell the classes apart.
- `WithExtension("xml")` replaces the extension, so the files are `*.expected.xml` and `*.received.xml`. Editors and code review then highlight the content. For a binary snapshot it can name the format, for example `SnapBinary(bytes).WithExtension("msgpack")`. The extension is letters and digits only. It does not change how SnapIt compares the content.

SnapIt writes snapshot files next to the source file of the test class. To put them somewhere else:

| Option | Test class file | Snapshot directory |
| --- | --- | --- |
| none | `<project>/Features/OrderTests.cs` | `<project>/Features/` |
| `[SnapItOptions(Directory = "Snapshots")]` on the class | `<project>/Features/OrderTests.cs` | `<project>/Features/Snapshots/` |
| The same, and `[SnapItOptions(Directory = "Slow")]` on the method | `<project>/Features/OrderTests.cs` | `<project>/Features/Snapshots/Slow/` |
| `[assembly: SnapItGlobalOptions(Directory = "Snapshots")]` | `<project>/Features/OrderTests.cs` | `<project>/Snapshots/Features/` |
| The global option, and `[SnapItOptions(Directory = "Orders")]` on the class | `<project>/Features/OrderTests.cs` | `<project>/Snapshots/Features/Orders/` |

The options stack from the outside in: the global option, then each class from the outermost to the innermost, then the method. SnapIt appends each directory to the one before it. An absolute path drops what came before it.

### Separate files for each environment

By default, a snapshot has one expected file for every environment that runs the test. If the content depends on the environment, give each environment its own file:

| Option | Part of the file name |
| --- | --- |
| `PerTargetFramework` | The `TargetFramework` of the test project, such as `net10.0` |
| `PerOperatingSystem` | `windows`, `linux` or `macos` |
| `PerArchitecture` | The architecture of the test process, such as `x64` or `arm64` |

```csharp
[assembly: SnapItGlobalOptions(PerTargetFramework = true)]   // every snapshot of the project

[SnapItOptions(PerOperatingSystem = true)]                   // a class or a method
public Task Summary() => Snap(...);                // OrderTests.Summary.net10.0.windows.expected.txt

public Task Layout() => Snap(...).PerArchitecture();         // one call
```

- For each option, the innermost level that sets it decides: the project, then the class, then the method, then the call. `[SnapItOptions(PerTargetFramework = false)]` or `.PerTargetFramework(false)` replaces `true` on a level outside it.
- The parts are always in the order of the table.
- Each environment needs its own expected file. When that file does not exist, SnapIt does not use a file with fewer parts in its place.
- When you set an option for a snapshot that already has an expected file, accept the new files and delete the old one. [`snapit orphans`](#expected-files-that-no-test-uses) finds the old file.
- `PerTargetFramework` uses the `TargetFramework` of the test project, not the version of the runtime that runs the test.
- On an operating system other than Windows, Linux and macOS, `PerOperatingSystem` throws `SnapshotConfigurationException`.

When a test project has several target frameworks, `dotnet test` runs them at the same time. Without `PerTargetFramework`, two target frameworks that fail on the same snapshot write the same received file. The file keeps the content of the test run that finished last. This also holds for the expected file with `--snapit-accept`. Each failure message still shows its own diff.

For other differences, such as the build configuration, put them in the name: `WithCaseName("release")`.

The tests need their source directory at run time. If you copy only the build output to another machine and run it there, the tests fail with `SnapshotConfigurationException`.

## What you can snapshot

| Input | Result |
| --- | --- |
| `string`, `ReadOnlySpan<char>` | The text |
| `Snap($"...")` | The text, formatted with the invariant culture |
| Any object: `Snap(value)` | `value.ToString()`, with the invariant culture. Records work well. SNAP002 warns when the type does not override `ToString()` |
| An exception: `Snap(exception)` | The type, the message and the inner exceptions, without the stack trace |
| `SnapJson(...)` | Indented JSON, from a value or from JSON that you already have, see [JSON](#json) |
| `Snap(value, (writer, v) => ...)` | The text that your code writes to a `TextWriter` |
| `Snap(value, async (writer, v, cancellationToken) => ...)` | The same with an asynchronous writer. It runs when the snapshot runs, and SnapIt compares the text while your code writes it |
| `ReadOnlySpan<byte>`, `byte[]`, `ReadOnlyMemory<byte>`, `Memory<byte>`, `ReadOnlySequence<byte>` | The bytes decoded as UTF-8. Bytes that are not UTF-8 throw `InvalidDataException` |
| `Stream`, `TextReader`, `PipeReader` | Read asynchronously, in chunks, and disposed afterwards. A `Stream` is read from its current position |
| `IEnumerable<string>`, `IAsyncEnumerable<string>` | The elements joined **without** separators, for sources that produce text piece by piece |
| `SnapLines(lines)` | Each element is one line |

Every byte input also takes an `Encoding`: `Snap(File.OpenRead("legacy.txt"), Encoding.Latin1)`. The snapshot file itself is always UTF-8.

Without an `Encoding`, a byte input must be valid UTF-8. This also applies to a `Stream` and a `PipeReader`. Other bytes fail the test with `InvalidDataException`, because replacement characters would hide a difference in the content. For binary content, use [`SnapBinary`](#binary-snapshots). With an explicit `Encoding`, also `Encoding.UTF8`, invalid bytes become replacement characters.

Asynchronous sources take a cancellation token: `await Snap(stream).WithCancellation(token);`.

SnapIt disposes a `Stream`, `TextReader` or `PipeReader` after it reads it, so `return Snap(File.OpenRead(path));` needs no `using`. Do not add one: SnapIt reads the source after the test method returns, and a `using` would close it too early.

After you write to a `MemoryStream`, set `Position = 0` before you pass it. A stream that is already at its end throws `ArgumentException`, because the snapshot would be empty.

`Snap(exception)` writes the type and the message of an exception, and then its inner exceptions:

```text
System.InvalidOperationException: The order cannot be loaded
  ---> System.FormatException: The id 'x1' is not a number
```

- SnapIt does not write the stack trace. The stack trace has file paths and line numbers, so it is different on each machine.
- An `AggregateException` has a line for each of its inner exceptions.
- SnapIt does not scrub a message. If a message has a value that changes, such as a path, use [`Replace`](#scrubbing-values-that-change).
- The type of the variable decides. `Snap((object)exception)` writes the text of `ToString()`, with the stack trace.
- In an interpolated string, `{exception}` is also the text of `ToString()`, and SNAP014 warns about it. Use `{exception.Message}` there.

### Lines

Use `SnapLines` when each element is one line:

```csharp
[Test]
public Task Names() => SnapLines(customers.Select(c => c.Name));
```

For text that ends with a newline, use `Snap(text).Split()`, not `SnapLines(text.Split('\n'))`. The last element of that split is an empty string, and `SnapLines` keeps it as an empty line.

## Selecting a part of the content

`From` and `To` cut the content at the first match of a marker. The result includes both markers.

```csharp
[Test]
public Task Items() =>
    Snap(File.OpenRead("big.json"))
        .From("\"items\"")
        .To("]");
```

A stream with only string markers is not read into memory, and reading stops at the `To` marker. For positions that a string marker cannot express, `FromIndex(s => ...)` and `ToIndex(s => ...)` take a callback on the content. A marker that is not found fails the test with `SnapshotFilterException`.

`Split()` changes to line mode, where filters work on lines:

```csharp
using SnapIt;

[Test]
public Task Region() =>
    Snap(code)
        .Split()
        .Exclude(Line.StartsWith("using "))
        .From(Line.Contains("#region Orders"))
        .To(l => l.Contains("#endregion", StringComparison.OrdinalIgnoreCase));
```

- `Include(...)` keeps the lines that match, and `Exclude(...)` removes them.
- `From(...)` and `To(...)` keep the first block between two lines, and the two lines themselves. In line mode they take a predicate, not a marker text: `From(Line.Contains("#region"))`.
- `Line` has ready-made predicates: `Contains`, `StartsWith`, `EndsWith`, `Is`, `Matches(regex)` and `IsBlank`. They compare ordinally. For anything else, write a lambda on `ReadOnlySpan<char>`.
- All steps run in the order you write them, and each step sees what the earlier steps kept.

## Scrubbing values that change

Mask IDs, times and machine names, so the snapshot stays the same on every run:

```csharp
public partial class LogTests
{
    [GeneratedRegex(@"\d{2}:\d{2}:\d{2}")]
    private static partial Regex Time { get; }

    [Test]
    public Task Log() =>
        Snap(log)
            .ScrubGuids()                                      // Guid_1, Guid_2, ...
            .ScrubDateTimes()                                  // DateTime_1, DateTime_2, ...
            .Replace(Time, "<time>")
            .Replace(Environment.MachineName, "<machine>");
}
```

- `ScrubGuids()` gives the same GUID the same number, so the snapshot still shows which IDs are equal.
- `ScrubDateTimes()` does the same for ISO 8601 date-times such as `2026-12-31T18:48:11.877Z`. System.Text.Json and the `"O"` format string write this format. It does not match other date formats, and it does not match a date without a time. Use `Replace` for those.
  - The same instant gets the same number, also when the offset is different (`18:48:11Z` and `02:48:11+08:00` of the next day). A value without an offset is compared as text.
  - In an interpolated string, write `{created:O}`. Without a format, .NET writes `12/31/2026 18:48:11`, and `ScrubDateTimes()` does not match that.
  - Call it before a `Replace` that matches a part of a date-time, such as `Time` above.
  - Two values that the code reads from the clock one after the other can be equal in one run and different in the next. Then the numbers change. For such values, use a fixed `TimeProvider`, or `Replace` with one placeholder.
- `Replace` takes a `Regex` and a replacement, a `Regex` and a `MatchEvaluator`, or two plain strings.
- To share scrubbers between tests, put them in an array of `Replacement` and pass it to `Replace`:

  ```csharp
  public static readonly Replacement[] Scrubbers =
  [
      Replacement.Guids,
      Replacement.DateTimes,
      new(Time, "<time>"),
      new(Environment.MachineName, "<machine>"),
  ];

  Snap(log).Replace(Scrubbers);
  ```

There is no global setting: tests that run in parallel must not change each other's results.

## JSON

`SnapJson` writes indented JSON to `*.expected.json` and `*.received.json`. For a value, pass the `JsonTypeInfo` of a `JsonSerializerContext`. This is safe under NativeAOT:

```csharp
[JsonSerializable(typeof(Order))]
public partial class MyJsonContext : JsonSerializerContext;

[Test]
public Task Json() => SnapJson(order, MyJsonContext.Default.Order);
```

For JSON that you already have, pass the text, the UTF-8 bytes or a stream:

```csharp
[Test]
public async Task Response()
{
    string body = await client.GetStringAsync("/orders/1");
    await SnapJson(body);
}

[Test]
public async Task ResponseStream()
{
    using HttpResponseMessage response = await client.GetAsync("/orders/1");
    await SnapJson(await response.Content.ReadAsStreamAsync());   // an HttpContent has no overload: pass its stream
}

[Test]
public Task File() => SnapJson(System.IO.File.OpenRead("orders.json"));   // read asynchronously, then disposed
```

| Input | Notes |
| --- | --- |
| `SnapJson(value, jsonTypeInfo)` | Serializes the value |
| `SnapJson(string)` | The text must be one JSON value |
| `SnapJson(ReadOnlySpan<byte>)`, `byte[]` | UTF-8. A leading byte order mark is ignored |
| `SnapJson(ReadOnlyMemory<byte>)`, `SnapJson(ReadOnlySequence<byte>)` | Same as the span |
| `SnapJson(Stream)`, `SnapJson(PipeReader)` | UTF-8, read when the snapshot runs, then disposed or completed. A leading byte order mark is ignored |
| `SnapJson(Utf8JsonReader)` | One JSON value from the reader's position. What follows it is not read |

SnapIt always indents the output with 2 spaces and does not escape non-ASCII text. It keeps the order of the properties and the text of numbers (`1.0` stays `1.0`).

The order of the properties is not always stable, for example for the keys of a `Dictionary` or the response of another service. Sort them then:

```csharp
[Test]
public Task Sorted() => SnapJson(body, SnapJsonOptions.SortKeys);
```

`SortKeys` sorts the properties of every object by name, also in nested objects and in objects inside arrays. The comparison is ordinal, so upper-case letters come before lower-case letters. Array elements keep their order.

`From`, `To`, `Split`, `Replace` and the other steps work on the indented text, as they do after `Snap`. For example, `SnapJson(order, MyJsonContext.Default.Order).ScrubDateTimes()` masks every date-time in the JSON. The file keeps the `.json` extension, also when the content that is left is not valid JSON.

To leave out a property or change a value, add a modifier to the resolver. This needs no SnapIt API:

```csharp
private static readonly JsonSerializerOptions Options = new()
{
    TypeInfoResolver = MyJsonContext.Default.WithAddedModifier(static typeInfo =>
    {
        if (typeInfo.Type != typeof(Order))
        {
            return;
        }

        foreach (JsonPropertyInfo property in typeInfo.Properties)
        {
            if (property.Name == "CreatedAt")
            {
                property.ShouldSerialize = static (_, _) => false;
            }
        }
    }),
};

[Test]
public Task JsonWithoutDate() => SnapJson(order, (JsonTypeInfo<Order>)Options.GetTypeInfo(typeof(Order)));
```

## Binary snapshots

`SnapBinary` compares bytes exactly, for example to check that a wire format does not change. The files are `*.expected.bin` and `*.received.bin`.

```csharp
[Test]
public Task Wire() => SnapBinary(order, (writer, v) => MessagePackSerializer.Serialize(writer, v));
```

It takes the same byte inputs as `Snap`: `ReadOnlySpan<byte>`, `byte[]`, `ReadOnlyMemory<byte>`, `ReadOnlySequence<byte>`, a `Stream`, a `PipeReader`, and an `IEnumerable` or `IAsyncEnumerable` of `ReadOnlyMemory<byte>` fragments. There is no `From`, `To`, `Split` or `Replace`: they work on text.

It also takes a value with a writer on `IBufferWriter<byte>`, as above. An asynchronous writer writes to a `Stream`:

```csharp
[Test]
public Task WireAsync() =>
    SnapBinary(order, (stream, v, cancellationToken) => MessagePackSerializer.SerializeAsync(stream, v, cancellationToken: cancellationToken));
```

An asynchronous writer has a `CancellationToken` parameter. An `async` lambda without it would be the synchronous writer, and SNAP012 reports that. SNAP012 also reports a lambda that returns a task without `async`, such as `(writer, v) => WriteAsync(writer, v)`.

## The `snapit` tool

```shell
snapit diff [--filter <pattern>] [path...]        # show how received snapshots differ from expected ones
snapit accept [--filter <pattern>] [path...]      # rename received snapshots to expected, replacing the expected files
snapit orphans [--delete] [--strict] [path...]    # list expected files that no test uses, or delete them
```

Each `path` is a directory or one received or expected file. The tool searches a directory recursively, except for `bin/` and `obj/`. The default is the current directory.

`--filter` keeps the snapshots whose name matches a pattern. The name is the file name without `.received` and the extension. `*` matches any number of characters, `?` matches one, and the tool ignores case. The pattern must match the whole name:

```shell
snapit accept --filter "OrderTests.*"      # every snapshot of OrderTests
snapit diff --filter "*@level=gold" test   # one case of a parameterized test, under test/
```

```text
--- expected: C:\src\Shop.Tests\OrderTests.Summary.expected.txt
+++ received: C:\src\Shop.Tests\OrderTests.Summary.received.txt
@@ -1,4 +1,4 @@
 Order 1042
 Customer: Ada
-Total: 10.00
+Total: 12.50
 Status: Shipped
```

- A received file without an expected file is shown as a new snapshot, with every line added.
- For a binary snapshot, `snapit diff` shows the length of both files and a hex dump around the first different byte.
- The output has color on a terminal. Set `NO_COLOR` to turn it off.
- Exit codes: `0` no differences, `1` differences found, `2` usage or IO error.

Without installing it, the tool runs with `dnx SnapIt.Tool diff`.

### Expected files that no test uses

When you rename or delete a test, or change the arguments of a parameterized test, the old expected file stays in the repository. To find these files, run all tests with `--snapit-track`, and then run `snapit orphans`:

```shell
dotnet test --snapit-track
snapit orphans
```

```text
orphaned: C:\src\Shop.Tests\OrderTests.Discount@level=bronze.expected.txt
orphaned: C:\src\Shop.Tests\OrderTests.OldName.expected.txt
orphaned, delete manually: C:\src\Shop.Tests\Moved\CustomerTests.Summary.expected.txt
Orphaned expected files: 3
Orphaned expected files to delete manually: 1
Not checked, for another environment: 3
```

- With `--snapit-track`, each test process records the snapshots that it compares. It writes the record to its output directory when it ends. The environment variable `SNAPIT_TRACK=1` does the same. Use the variable with VSTest, and when you run an xUnit v3 test executable directly.
- `snapit orphans [path...]` reads the records under each path, also in `bin/`. The default is the current directory. It then lists the expected files of those test projects that no snapshot used. It does not check a test project that has no record.
- Without `--delete`, the tool only lists the files. `snapit orphans --delete` deletes them and prints `deleted:` for each one. Read the list first, and review the change with `git status` before you commit it.
- `--delete` only deletes a file in a directory that a `Snap` call of the test project uses. The tool lists every other orphaned file with `orphaned, delete manually:`, also with `--delete`:
  - A file in a directory of the project that no `Snap` call uses. It can be a file from another tool, for example a fixture that a test reads.
  - A file in a snapshot directory outside the project directory. Another test project can use the same directory.
- The tool counts three kinds of files and does not list or delete them:
  - A file for another environment. The snapshot has `PerTargetFramework`, `PerOperatingSystem` or `PerArchitecture`, and the file has another value for that part of its name.
  - A file of a test that did not run, for example a test that was skipped.
  - A file that is newer than every record of its test project. It can be the expected file of a test that you added after the last tracked run.
- The record must come from a complete run in which every test passes. When a parameterized test runs, the tool lists the files of its cases that did not reach `Snap` as orphaned. This happens with a filter that runs only some cases, with a case that fails or is skipped before the call, with a run that stops early, and with a retry that runs only the failed tests.
- The tool cannot protect the files of a call with a `WithName` that is not a constant. When such a call does not run, the tool lists its files as orphaned.
- Every file in the project directory with a name like `*.expected.txt` counts as an expected file, also a file from another tool. `--delete` deletes such a file when it is in a directory that a `Snap` call uses.
- The tool needs a record of every target framework of a test project, because a test can exist in one target framework only. When a record is missing, the tool prints a warning, and `--delete` stops and deletes nothing. `--strict` stops too. If the tests of a project do not run on every value of `TargetFrameworks`, set `<SnapItProjectTargetFrameworks>` in the project file to the ones that run, separated by semicolons like `TargetFrameworks`.
- If two test projects put snapshots in one directory inside a project directory, track both.
- A record must not be older than the test assembly next to it. A test that you add after the record is not in it, so its expected file looks orphaned. For an older record the tool prints a warning, and `--delete` stops and deletes nothing. `--strict` stops too. Run all tests with `--snapit-track` again then.
- Use `snapit orphans --strict` on a CI server. A warning does not change the exit code, so the build passes with a record that is missing or too old. With `--strict`, the tool stops with exit code `2` and lists nothing. `--strict` alone deletes nothing, and the three counted kinds of files do not stop it.
- Exit codes: `0` no orphaned files, or `--delete` deleted all of them. `1` orphaned files are left. `2` usage or IO error, no record that the tool can use, or `--delete` or `--strict` with a record that is too old or missing. So a CI server can fail a build that has orphaned files.

## Exceptions

`SnapItException` has three subclasses:

| Exception | When |
| --- | --- |
| `SnapshotMismatchException` | The content differs, or there is no expected file |
| `SnapshotFilterException` | A `From`/`To` marker is not found, or an index is out of range |
| `SnapshotConfigurationException` | The source directory is missing, two snapshots use the same file, and similar setup problems |

Errors in the input or in the arguments are **not** `SnapItException`, so `catch (SnapItException)` does not catch them:

| Exception | When |
| --- | --- |
| `JsonException` | Invalid JSON given to `SnapJson`, or a failure in the serializer |
| `ArgumentException`, `ArgumentNullException` | A `null` or empty argument, such as an empty marker, or a stream that is already at its end |
| `InvalidDataException` | Bytes that are not valid UTF-8, given to `Snap` without an `Encoding` |
| `InvalidOperationException` | A `Snap` call that the generator did not intercept, or a `default` builder |
| `RegexMatchTimeoutException` | A regex in `Replace` or `Line.Matches` that takes too long |

Exceptions from your own code, such as a writer or an iterator, are not wrapped either.

For content that is in memory, `From`, `To`, `FromIndex`, `ToIndex` and `Replace` run at the call. So an exception of a callback or a regex comes from the line that has the call. For an asynchronous source, such as a `Stream`, it comes when the snapshot runs.

## Diagnostics

The generator reports mistakes at compile time:

| ID | Severity | Meaning |
| --- | --- | --- |
| SNAP001 | Error | `Snap` outside a test method without `WithName`. The name must be different for each test that reaches the call |
| SNAP002 | Warning | The type does not override `ToString()` |
| SNAP003 | Error | Several `Snap` calls in one test without `WithCaseName` or `WithName` |
| SNAP004 | Error | The test framework version cannot give the arguments of a parameterized test |
| SNAP005 | Error | Code uses a type from `SnapIt.Internal` |
| SNAP006 | Error | The generator cannot tell which `Snap` overload a call uses. Fix other compile errors in the call first. If an argument's type comes from another source generator, cast the argument, or pass a writer as a lambda |
| SNAP007 | Error | Two `Snap` calls would use the same file |
| SNAP008 | Warning | A parameter type does not override `ToString()`, so every case gets the same file name |
| SNAP009 | Error | The result of `Snap` is thrown away, so nothing is compared |
| SNAP010 | Warning | `Snap` gets a string collection such as `string[]`, or the lines of `File.ReadLines` or `File.ReadLinesAsync`. You probably want `SnapLines` |
| SNAP011 | Warning | A parameterized test gives `WithCaseName` a constant |
| SNAP012 | Error | An `async` lambda, a lambda that returns a task, or an `async void` method is the writer of the synchronous `Snap(value, writer)` or `SnapBinary(value, writer)`. Add a `CancellationToken` parameter and return `Task` to use the asynchronous writer |
| SNAP013 | Error | An attribute sets `PerTargetFramework = true`, but the build does not give the target framework to the generator. Build the project with MSBuild |
| SNAP014 | Warning | The interpolated string of `Snap($"...")` contains an exception. Its text there is `ToString()`, which contains the stack trace after the exception is thrown. Use `{e.Message}`, or snapshot the exception by itself with `Snap(e)` |

## License

[MIT](LICENSE)
