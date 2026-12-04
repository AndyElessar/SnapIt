namespace SnapIt.Tests;

public class ExceptionHierarchyTests
{
    // Compiles without a default arm only because SnapItException is a closed class
    // (otherwise CS8509 fails the build, since warnings are errors).
    private static string Kind(SnapItException ex) => ex switch
    {
        SnapshotMismatchException => "mismatch",
        SnapshotFilterException => "filter",
        SnapshotConfigurationException => "configuration",
    };

    [Test]
    public async Task Switch_OverClosedHierarchy_IsExhaustive()
    {
        await Assert.That(Kind(new SnapshotFilterException(new("dir", "MyTest.Method"), "x"))).IsEqualTo("filter");
    }

    [Test]
    public async Task FilterException_NamesTheSnapshot_ThenTheStepThatFailed()
    {
        SnapshotFilterException exception = new(new("dir", "MyTest.Method", "@case"), "From: the marker \"x\" was not found");

        await Assert.That(exception.Message.ReplaceLineEndings("\n")).IsEqualTo(
            "Snapshot filter failed: MyTest.Method@case\n  From: the marker \"x\" was not found");
    }
}
