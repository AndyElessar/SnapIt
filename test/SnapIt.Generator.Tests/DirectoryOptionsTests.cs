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
    public async Task ClassOption_TakesPrecedenceOverGlobalOption()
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

        await Assert.That(result.GeneratedSource!).Contains("null, \"Local\")");
        await Assert.That(result.GeneratedSource!).DoesNotContain("\"Global\"");
    }

    [Test]
    public async Task NestedClass_UsesOptionOfOuterClass()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run("""
            [SnapIt.SnapItOptions(Directory = "Outer")]
            public class Outer
            {
                public class Inner
                {
                    [TUnit.Core.Test]
                    public Task Method() => Snap("x");
                }
            }
            """);

        await Assert.That(result.GeneratedSource!).Contains("null, \"Outer\")");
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
