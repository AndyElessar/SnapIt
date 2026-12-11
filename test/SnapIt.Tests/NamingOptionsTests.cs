using SnapIt.Internal;

namespace SnapIt.Tests;

public class NamingOptionsTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snapit-").FullName;

    [After(Test)]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    private SnapshotTarget Target => new(_dir, "MyTest.Method", "@p1=a");

    /// <summary>Runs the snapshot (it fails because there is no expected file) and returns the received file name.</summary>
    private async Task<string> ReceivedFileName(Func<Task> snap)
    {
        await Assert.ThrowsAsync<SnapshotMismatchException>(snap);
        return Path.GetFileName(Directory.GetFiles(_dir, "*.received.txt").Single());
    }

    [Test]
    public async Task Default_UsesBaseNameAndSuffix()
    {
        string name = await ReceivedFileName(() => SnapFactory.Create("x", Target));

        await Assert.That(name).IsEqualTo("MyTest.Method@p1=a.received.txt");
    }

    [Test]
    public async Task WithName_ReplacesBaseName_AndKeepsSuffix()
    {
        string name = await ReceivedFileName(() => SnapFactory.Create("x", Target).WithName("Custom"));

        await Assert.That(name).IsEqualTo("Custom@p1=a.received.txt");
    }

    [Test]
    public async Task WithCaseName_ReplacesSuffix()
    {
        string name = await ReceivedFileName(() => SnapFactory.Create("x", Target).WithCaseName("Case1"));

        await Assert.That(name).IsEqualTo("MyTest.Method@Case1.received.txt");
    }

    [Test]
    public async Task WithCaseName_Empty_RemovesSuffix()
    {
        string name = await ReceivedFileName(() => SnapFactory.Create("x", Target).WithCaseName(""));

        await Assert.That(name).IsEqualTo("MyTest.Method.received.txt");
    }

    [Test]
    public async Task BothOptions_CanBeCombined()
    {
        string name = await ReceivedFileName(() =>
            SnapFactory.Create("x", Target).WithCaseName("Case1").WithName("Custom"));

        await Assert.That(name).IsEqualTo("Custom@Case1.received.txt");
    }

    private SnapshotTarget PerFramework =>
        Target with { TargetFramework = "net10.0", Variants = SnapshotVariants.TargetFramework };

    [Test]
    public async Task TargetFramework_IsTheLastPartOfTheName()
    {
        string name = await ReceivedFileName(() => SnapFactory.Create("x", PerFramework));

        await Assert.That(name).IsEqualTo("MyTest.Method@p1=a.net10.0.received.txt");
    }

    [Test]
    public async Task TargetFramework_WithoutTheVariant_IsNotInTheName()
    {
        string name = await ReceivedFileName(() => SnapFactory.Create("x", Target with { TargetFramework = "net10.0" }));

        await Assert.That(name).IsEqualTo("MyTest.Method@p1=a.received.txt");
    }

    [Test]
    public async Task TargetFramework_StaysAfterWithNameAndWithCaseName()
    {
        string name = await ReceivedFileName(() =>
            SnapFactory.Create("x", PerFramework).WithCaseName("Case1").WithName("Custom"));

        await Assert.That(name).IsEqualTo("Custom@Case1.net10.0.received.txt");
    }

    [Test]
    public async Task TargetFramework_IsInTheExpectedPathToo()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "MyTest.Method@p1=a.net10.0.expected.txt"), "x");

        await SnapFactory.Create("x", PerFramework);

        await Assert.That(Directory.GetFiles(_dir, "*.received.*")).IsEmpty();
    }

    [Test]
    public async Task PerMethods_AddTheirPartsInAFixedOrder()
    {
        // The calls are in another order than the parts
        string name = await ReceivedFileName(() => SnapFactory.Create("x", Target with { TargetFramework = "net10.0" })
            .PerArchitecture().PerOperatingSystem().PerTargetFramework());

        await Assert.That(name).IsEqualTo(
            $"MyTest.Method@p1=a.net10.0.{SnapshotVariantNames.OperatingSystem}.{SnapshotVariantNames.Architecture}.received.txt");
    }

    [Test]
    public async Task PerMethod_WithFalse_RemovesThePartOfTheOptions()
    {
        SnapshotTarget target = PerFramework with { Variants = SnapshotVariants.TargetFramework | SnapshotVariants.OperatingSystem };

        string name = await ReceivedFileName(() => SnapFactory.Create("x", target).PerTargetFramework(false));

        await Assert.That(name).IsEqualTo($"MyTest.Method@p1=a.{SnapshotVariantNames.OperatingSystem}.received.txt");
    }

    [Test]
    public async Task PerMethods_WorkInLineMode()
    {
        string name = await ReceivedFileName(() => SnapFactory.Create("x", Target).Split().PerArchitecture());

        await Assert.That(name).IsEqualTo($"MyTest.Method@p1=a.{SnapshotVariantNames.Architecture}.received.txt");
    }

    [Test]
    public async Task PerTargetFramework_WithoutATargetFramework_Throws()
    {
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).PerTargetFramework(); })
            .Throws<SnapshotConfigurationException>();
    }

    [Test]
    public async Task VariantNames_AreLowerCaseAndShellSafe()
    {
        await Assert.That(SnapshotVariantNames.OperatingSystem).IsEqualTo(
            OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "macos");
        await Assert.That(SnapshotVariantNames.Architecture).IsEqualTo(
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant());
    }

    [Test]
    public async Task Names_AreMadeShellSafe()
    {
        string name = await ReceivedFileName(() =>
            SnapFactory.Create("x", Target).WithName("a/b c").WithCaseName("x@y"));

        await Assert.That(name).IsEqualTo("a_b_c@x_y.received.txt");
    }

    [Test]
    [Arguments("")]
    [Arguments("  ")]
    public async Task WithName_Blank_Throws(string fileName)
    {
        await Assert.That(() => { _ = SnapFactory.Create("x", Target).WithName(fileName); }).Throws<ArgumentException>();
    }
}
