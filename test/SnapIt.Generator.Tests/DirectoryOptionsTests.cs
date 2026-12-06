namespace SnapIt.Generator.Tests;

public class DirectoryOptionsTests
{
    private const string ResolveCall = "global::SnapIt.Internal.SnapshotDirectory.Resolve(";

    [Test]
    public async Task NoOptions_UsesSourceDirectoryLiteral()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap("x");
            }
            """);

        await Assert.That(result.GeneratedSource!).DoesNotContain(ResolveCall);
    }

    [Test]
    public async Task ClassOption_ResolvesAgainstSourceDirectory()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            [SnapIt.SnapItOptions(Directory = "Snapshots")]
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap("x");
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Snap(result.GeneratedSource!);
    }

    [Test]
    public async Task GlobalOption_ResolvesAgainstProjectDirectory()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            [assembly: SnapIt.SnapItGlobalOptions(Directory = "Snapshots")]

            public class MyTest
            {
                [TUnit.Core.Test]
                [TUnit.Core.Arguments("a")]
                public Task Method(string p1) => Snap(p1);
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Snap(result.GeneratedSource!);
    }

    [Test]
    public async Task ClassOption_IsAppendedToTheGlobalOption_AndTheProjectIsTheRoot()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            [assembly: SnapIt.SnapItGlobalOptions(Directory = "Global")]

            [SnapIt.SnapItOptions(Directory = "Local")]
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap("x");
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("""
            Resolve("C:\\repo\\tests", "C:\\repo\\", "Global", "Local"), "MyTest.Method", Root: "C:\\repo\\")
            """.Trim());
    }

    [Test]
    public async Task NestedClassesAndTheMethod_StackFromTheOutsideIn()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            [SnapIt.SnapItOptions(Directory = "Outer")]
            public class Outer
            {
                public class Middle
                {
                    [SnapIt.SnapItOptions(Directory = "Inner")]
                    public class Inner
                    {
                        [TUnit.Core.Test]
                        [SnapIt.SnapItOptions(Directory = "Method")]
                        public Task Stacked() => Snap("x");

                        [TUnit.Core.Test]
                        public Task ClassesOnly() => Snap("x");
                    }
                }
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("null, \"Outer\", \"Inner\", \"Method\"), \"Outer.Middle.Inner.Stacked\", Root: \"C:\\\\repo\\\\tests\")");
        await Assert.That(result.GeneratedSource!).Contains("null, \"Outer\", \"Inner\"), \"Outer.Middle.Inner.ClassesOnly\"");
    }

    [Test]
    public async Task MethodOption_AppliesToCallsInLambdasAndLocalFunctions_ButNotWhenItIsOnThem()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                [SnapIt.SnapItOptions(Directory = "Method")]
                public Task InLambda()
                {
                    System.Func<Task> run = () => Snap("x");
                    return run();
                }

                [TUnit.Core.Test]
                public Task OnLocalFunction()
                {
                    [SnapIt.SnapItOptions(Directory = "Ignored")]
                    Task Run() => Snap("x");
                    return Run();
                }

                [SnapIt.SnapItOptions(Directory = "Helper")]
                public static Task Helper() => Snap("x").WithName("Shared");
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("null, \"Method\"), \"MyTest.InLambda\"");
        await Assert.That(result.GeneratedSource!).Contains("null, \"Helper\"), \"MyTest.Helper\"");
        await Assert.That(result.GeneratedSource!).DoesNotContain("Ignored");
    }

    [Test]
    public async Task SameName_InDifferentMethodDirectories_IsNotACollision()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                [SnapIt.SnapItOptions(Directory = "A")]
                public Task First() => Snap("x").WithName("Same");

                [TUnit.Core.Test]
                [SnapIt.SnapItOptions(Directory = "B")]
                public Task Second() => Snap("x").WithName("Same");

                [TUnit.Core.Test]
                [SnapIt.SnapItOptions(Directory = "b")]
                public Task Third() => Snap("x").WithName("Same");
            }
            """);

        await Assert.That(result.GeneratorDiagnostics.Select(d => d.Id)).IsEquivalentTo(["SNAP007"], CollectionOrdering.Matching);   // Second and Third
    }

    [Test]
    public async Task GlobalOption_WithoutProjectDirectory_IsIgnored()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            [assembly: SnapIt.SnapItGlobalOptions(Directory = "Snapshots")]

            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => Snap("x");
            }
            """, projectDirectory: null);

        await Assert.That(result.GeneratedSource!).DoesNotContain(ResolveCall);
    }
}
