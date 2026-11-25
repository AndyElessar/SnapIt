namespace SnapIt.Generator.Tests;

public class SnapGeneratorTests
{
    [Test]
    public async Task TestMethod_IsIntercepted()
    {
        var result = GeneratorHarness.Run("""
            namespace Demo;
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Basic() => Snap("x");
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Snap(result.GeneratedSource!);
    }

    [Test]
    public async Task ParameterizedTest_ReadsArgumentsFromTUnit()
    {
        var result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                [TUnit.Core.Arguments("a")]
                public Task Method(string p1, CancellationToken token) => Snap(p1);
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Snap(result.GeneratedSource!);
    }

    // Stand-in for MSTest 4.2+: TestContext.Current is [Experimental], so generated code must suppress it
    private const string MSTestWithCurrent = """
        namespace Microsoft.VisualStudio.TestTools.UnitTesting
        {
            public class TestMethodAttribute : System.Attribute { }
            public class TestContext
            {
                [System.Diagnostics.CodeAnalysis.Experimental("MSTESTEXP")]
                public static TestContext? Current => null;
                public object?[]? TestData => null;
            }
        }
        """;

    // Stand-in for MSTest before 4.2: no TestContext.Current
    private const string MSTestWithoutCurrent = """
        namespace Microsoft.VisualStudio.TestTools.UnitTesting
        {
            public class TestMethodAttribute : System.Attribute { }
            public class TestContext
            {
                public object?[]? TestData => null;
            }
        }
        """;

    [Test]
    public async Task ParameterizedTest_ReadsArgumentsFromMSTest_AndSuppressesExperimental()
    {
        var result = GeneratorHarness.Run(MSTestWithCurrent + """

            public class MyTest
            {
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod]
                public Task Method(string p1) => Snap(p1);
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("#pragma warning disable MSTESTEXP");
        await Assert.That(result.GeneratedSource!).Contains(
            "global::Microsoft.VisualStudio.TestTools.UnitTesting.TestContext.Current?.TestData");
    }

    [Test]
    public async Task ParameterizedTest_WithUnsupportedFrameworkVersion_ReportsSnap004()
    {
        var result = GeneratorHarness.Run(MSTestWithoutCurrent + """

            public class MyTest
            {
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod]
                public Task Method(string p1) => Snap(p1);
            }
            """);

        var diagnostic = result.GeneratorDiagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("SNAP004");
        await Assert.That(diagnostic.GetMessage()).Contains("TestContext.Current.TestData");
        await Assert.That(diagnostic.GetMessage()).Contains("MSTest 4.2 or later");
        await Assert.That(diagnostic.Location.GetLineSpan().StartLinePosition.Line).IsEqualTo(11);
        await Assert.That(result.GeneratedSource).IsNull();
    }

    [Test]
    public async Task ParameterlessTest_DoesNotNeedArgumentsApi()
    {
        var result = GeneratorHarness.Run(MSTestWithoutCurrent + """

            public class MyTest
            {
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod]
                public Task Method() => Snap("x");
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
    }

    [Test]
    public async Task NestedAndGenericClasses_UseDotSeparatedNamesWithoutTypeArguments()
    {
        var result = GeneratorHarness.Run("""
            public class Outer<T>
            {
                public class Inner
                {
                    [TUnit.Core.Test]
                    public Task Method() => Snap("x");
                }
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("\"Outer.Inner.Method\"");
    }

    [Test]
    public async Task LambdaAndLocalFunction_UseEnclosingTestMethod()
    {
        var result = GeneratorHarness.Run("""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method()
                {
                    Func<Task> a = () => Snap("a");
                    return Local();
                    Task Local() => a();
                }
            }
            """);

        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("\"MyTest.Method\"");
    }

    [Test]
    public async Task InheritedTestMethod_UsesDeclaringClass()
    {
        var result = GeneratorHarness.Run("""
            public abstract class BaseTest
            {
                [TUnit.Core.Test]
                public Task Shared() => Snap("x");
            }
            public class Derived : BaseTest { }
            """);

        await Assert.That(result.GeneratedSource!).Contains("\"BaseTest.Shared\"");
    }

    [Test]
    public async Task NonTestMethod_IsNotIntercepted()
    {
        var result = GeneratorHarness.Run("""
            public class Helper
            {
                public Task NotATest() => Snap("x");
            }
            """);

        await Assert.That(result.GeneratedSource).IsNull();
    }

    [Test]
    public async Task OtherSnapMethods_AreIgnored()
    {
        var result = GeneratorHarness.Run("""
            public class MyTest
            {
                static Task Snap(int value) => Task.CompletedTask;

                [TUnit.Core.Test]
                public Task Method() => Snap(1);
            }
            """);

        await Assert.That(result.GeneratedSource).IsNull();
    }

    [Test]
    public async Task Output_IsDeterministic()
    {
        var source = """
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Basic() => Snap("x");
            }
            """;

        var first = GeneratorHarness.Run(source);
        var second = GeneratorHarness.Run(source);

        await Assert.That(second.GeneratedSource).IsEqualTo(first.GeneratedSource);
    }
}
