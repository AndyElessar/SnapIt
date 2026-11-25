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
        await Assert.That(Kind(new SnapshotFilterException("x"))).IsEqualTo("filter");
    }
}
