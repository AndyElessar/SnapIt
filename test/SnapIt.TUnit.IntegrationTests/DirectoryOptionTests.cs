namespace SnapIt.TUnit.IntegrationTests;

/// <summary>Directory options stack from the outside in (design.md §7.2).</summary>
[SnapItOptions(Directory = "Snapshots")]
public class DirectoryOptionTests
{
    [Test]
    public Task StoredInSubdirectory() => Snap("stored in Snapshots/");

    [Test]
    [SnapItOptions(Directory = "Method")]
    public Task MethodOption_IsAppendedToTheClassOption() => Snap("stored in Snapshots/Method/");

    [SnapItOptions(Directory = "Nested")]
    public class Inner
    {
        [Test]
        [SnapItOptions(Directory = "../Sibling")]
        public Task NestedClassAndMethod_Stack() => Snap("stored in Snapshots/Sibling/");
    }
}
