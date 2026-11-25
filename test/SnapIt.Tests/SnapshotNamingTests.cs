using System.Globalization;
using SnapIt.Internal;

namespace SnapIt.Tests;

public class SnapshotNamingTests
{
    [Test]
    public async Task Build_AppendsParameterSuffix()
    {
        var name = SnapshotNaming.Build("C.M", ["p1", "p2"], ["a", 1]);

        await Assert.That(name).IsEqualTo("C.M@p1=a@p2=1");
    }

    [Test]
    public async Task Build_SkipsExcludedParameters()
    {
        var name = SnapshotNaming.Build("C.M", ["p1", null], ["a", CancellationToken.None]);

        await Assert.That(name).IsEqualTo("C.M@p1=a");
    }

    [Test]
    public async Task Build_AcceptsValuesWithoutExcludedParameters()
    {
        var name = SnapshotNaming.Build("C.M", [null, "p1", null, "p2"], ["a", "b"]);

        await Assert.That(name).IsEqualTo("C.M@p1=a@p2=b");
    }

    [Test]
    public async Task Build_WithAllParametersExcluded_HasNoSuffix()
    {
        var name = SnapshotNaming.Build("C.M", [null], [CancellationToken.None]);

        await Assert.That(name).IsEqualTo("C.M");
    }

    [Test]
    public async Task Build_WithMismatchedValues_Throws()
    {
        await Assert.That(() => SnapshotNaming.Build("C.M", ["p1"], null)).Throws<SnapshotConfigurationException>();
        await Assert.That(() => SnapshotNaming.Build("C.M", ["p1"], [1, 2])).Throws<SnapshotConfigurationException>();
        await Assert.That(() => SnapshotNaming.Build("C.M", ["p1", "p2", null], [1])).Throws<SnapshotConfigurationException>();
    }

    [Test]
    public async Task FormatValue_UsesInvariantCulture()
    {
        // A customized clone instead of a named culture such as "de-DE": named cultures are not
        // available when .NET runs in globalization-invariant mode (e.g. Linux without ICU)
        CultureInfo commaDecimal = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        commaDecimal.NumberFormat.NumberDecimalSeparator = ",";

        CultureInfo previous = CultureInfo.CurrentCulture;
        string currentCultureText;
        string formatted;
        CultureInfo.CurrentCulture = commaDecimal;
        try
        {
            currentCultureText = 1.5.ToString();
            formatted = SnapshotNaming.FormatValue(1.5);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        // The first assertion proves the comma culture was in effect
        await Assert.That(currentCultureText).IsEqualTo("1,5");
        await Assert.That(formatted).IsEqualTo("1.5");
    }

    [Test]
    [Arguments(null, "null")]
    [Arguments("a/b:c", "a_b_c")]
    [Arguments("line\nbreak", "line_break")]
    [Arguments("x@y,z[0] (a)", "x_y_z_0___a_")]
    [Arguments("$HOME;rm -rf", "_HOME_rm_-rf")]
    [Arguments("a.b_c-d+e=f", "a.b_c-d+e=f")]
    [Arguments("中文", "中文")]
    public async Task FormatValue_KeepsOnlyShellSafeChars(object? value, string expected)
    {
        await Assert.That(SnapshotNaming.FormatValue(value)).IsEqualTo(expected);
    }

    [Test]
    public async Task FormatValue_JoinsCollectionsWithPlus()
    {
        await Assert.That(SnapshotNaming.FormatValue(new[] { 1, 2, 3 })).IsEqualTo("1+2+3");
    }

    [Test]
    public async Task FormatValue_TruncatesLongValues()
    {
        var value = SnapshotNaming.FormatValue(new string('x', 80));

        await Assert.That(value.Length).IsEqualTo(50);
    }
}
