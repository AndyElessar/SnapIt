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
        await Snap(result.GeneratedSource!).Replace(GeneratorHarness.LocationData);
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
        await Snap(result.GeneratedSource!).Replace(GeneratorHarness.LocationData);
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
        await Assert.That(diagnostic.GetMessage()).StartsWith("MSTest 4.2 or later is required. ");
        await Assert.That(diagnostic.Location.GetLineSpan().StartLinePosition.Line).IsEqualTo(11);
        await Assert.That(result.GeneratedSource).IsNull();
    }

    // Stand-in for NUnit: [Test] and [TestCase] share no base class, only the test builder interfaces
    private const string NUnitApi = """
        namespace NUnit.Framework.Interfaces
        {
            public interface ISimpleTestBuilder { }
            public interface ITestBuilder { }
        }
        namespace NUnit.Framework
        {
            public class TestAttribute : System.Attribute, NUnit.Framework.Interfaces.ISimpleTestBuilder { }
            public class TestCaseAttribute(params object?[] args) : System.Attribute, NUnit.Framework.Interfaces.ITestBuilder { }
            public class TestContext
            {
                public static TestContext CurrentContext => null!;
                public TestAdapter Test => null!;
                public class TestAdapter
                {
                    public object?[] Arguments => [];
                }
            }
        }
        """;

    [Test]
    public async Task ParameterizedTest_ReadsArgumentsFromNUnit()
    {
        var result = GeneratorHarness.Run(NUnitApi + """

            public class MyTest
            {
                [NUnit.Framework.TestCase("a")]
                public Task Method(string p1) => Snap(p1);
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains(
            "global::NUnit.Framework.TestContext.CurrentContext?.Test?.Arguments");
    }

    // Stand-in for xUnit v3: the argument values are on IXunitTest, so TestContext.Current.Test is cast
    private const string XunitV3Api = """
        namespace Xunit.v3
        {
            public interface IFactAttribute { }
            public interface IXunitTest : Xunit.Sdk.ITest
            {
                object?[] TestMethodArguments { get; }
            }
        }
        namespace Xunit.Sdk
        {
            public interface ITest { }
        }
        namespace Xunit
        {
            public class FactAttribute : System.Attribute, Xunit.v3.IFactAttribute { }
            public class TheoryAttribute : FactAttribute { }
            public interface ITestContext
            {
                Xunit.Sdk.ITest? Test { get; }
            }
            public class TestContext
            {
                public static ITestContext Current => null!;
            }
        }
        """;

    [Test]
    public async Task ParameterizedTest_ReadsArgumentsFromXunitV3()
    {
        var result = GeneratorHarness.Run(XunitV3Api + """

            public class MyTest
            {
                [Xunit.Theory]
                public Task Method(string p1) => Snap(p1);
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains(
            "(global::Xunit.TestContext.Current?.Test as global::Xunit.v3.IXunitTest)?.TestMethodArguments");
    }

    [Test]
    public async Task ParameterizedTest_WithXunitV2_ReportsSnap004()
    {
        // xUnit v2: FactAttribute exists, but there is no TestContext
        var result = GeneratorHarness.Run("""
            namespace Xunit
            {
                public class FactAttribute : System.Attribute { }
                public class TheoryAttribute : FactAttribute { }
            }

            public class MyTest
            {
                [Xunit.Theory]
                public Task Method(string p1) => Snap(p1);
            }
            """);

        var diagnostic = result.GeneratorDiagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo("SNAP004");
        await Assert.That(diagnostic.GetMessage()).Contains("(TestContext.Current.Test as IXunitTest).TestMethodArguments");
        await Assert.That(diagnostic.GetMessage()).Contains("xUnit v3 is required");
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
    [Arguments("int value", "1")]
    [Arguments("int a, int b", "1, 2")]   // Two arguments, as the writer overloads have
    public async Task OtherSnapMethods_AreIgnored(string parameters, string arguments)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public class MyTest
            {
                static Task Snap({{parameters}}) => Task.CompletedTask;

                [TUnit.Core.Test]
                public Task Method() => Snap({{arguments}});
            }
            """);

        await Assert.That(result.GeneratedSource).IsNull();
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
    }

    [Test]
    [Arguments("SnapIt.Snapshot.Snap(\"x\")")]
    [Arguments("global::SnapIt.Snapshot.Snap(\"x\")")]
    [Arguments("Snapshot.Snap(\"x\")")]
    public async Task QualifiedCall_IsIntercepted(string call)
    {
        // What a project with SnapItImplicitUsings=false writes
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            using SnapIt;

            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => {{call}};
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("Snap0(string arg0)");
        await Assert.That(result.GeneratedSource!).Contains("\"MyTest.Method\"");
    }

    [Test]
    public async Task TestAttributeWithoutParameters_OfNUnit_IsATestMethod()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run(NUnitApi + """

            public class MyTest
            {
                [NUnit.Framework.Test]
                public Task Method() => Snap("x");
            }
            """);

        // Not a test method would be SNAP001
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains("\"MyTest.Method\"");
    }

    [Test]
    public async Task AttributeDerivedFromATestAttribute_IsATestMethod_OfThatFramework()
    {
        GeneratorHarness.Result result = GeneratorHarness.Run(MSTestWithCurrent + """

            public class RetryTestMethodAttribute : Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute { }

            public class MyTest
            {
                [RetryTestMethod]
                public Task Method(string p1) => Snap(p1);
            }
            """);

        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains(
            "global::Microsoft.VisualStudio.TestTools.UnitTesting.TestContext.Current?.TestData");
    }

    [Test]
    [Arguments("SnapJson(new Derived(\"a\"), Info)",
        "Snap0(global::Base arg0, global::System.Text.Json.Serialization.Metadata.JsonTypeInfo<global::Base> arg1, global::SnapIt.SnapJsonOptions arg2)")]
    [Arguments("Snap<Base>(new Derived(\"a\"), (w, p) => w.Write(p.Name))",
        "Snap0(global::Base arg0, global::SnapIt.SnapWriter<global::Base> arg1)")]
    [Arguments("SnapBinary<Base?>(null, (w, p) => { })",
        "Snap0(global::Base? arg0, global::SnapIt.SnapBinaryWriter<global::Base?> arg1)")]
    public async Task GenericOverload_WhoseTypeArgumentIsNotTheTypeOfTheValue_GetsTheSignatureOfTheCall(string call, string signature)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            using System.Text.Json.Serialization.Metadata;

            public record Base(string Name);
            public record Derived(string Name) : Base(Name);

            public class MyTest
            {
                static JsonTypeInfo<Base> Info => null!;

                [TUnit.Core.Test]
                public Task Method() => {{call}};
            }
            """);

        // A signature that differs from the call would be a compile error of the interceptor
        await Assert.That(result.GeneratorDiagnostics).IsEmpty();
        await Assert.That(result.CompilationErrors).IsEmpty();
        await Assert.That(result.GeneratedSource!).Contains(signature);
    }

    [Test]
    [Arguments("Snap(\"a\").Split().From(\"x\")", "From")]
    [Arguments("Snap(\"a\").Split().To(\"x\")", "To")]
    [Arguments("Snap(new System.IO.StringReader(\"a\")).Split().From(\"x\")", "From")]
    [Arguments("SnapLines([\"a\"]).To(\"x\")", "To")]
    public async Task MarkerTextInLineMode_IsACompileErrorThatNamesThePredicate(string snap, string method)
    {
        GeneratorHarness.Result result = GeneratorHarness.Run($$"""
            public class MyTest
            {
                [TUnit.Core.Test]
                public Task Method() => {{snap}};
            }
            """);

        // Without the overload it would be CS1503: cannot convert from 'string' to 'SnapIt.LinePredicate'
        Microsoft.CodeAnalysis.Diagnostic error = result.CompilationErrors.Single();
        await Assert.That(error.Id).IsEqualTo("CS0619");
        await Assert.That(error.GetMessage()).Contains($"Use {method}(Line.Contains(\"...\"))");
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
