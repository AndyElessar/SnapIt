namespace SnapIt.TUnit.IntegrationTests;

public class LineModeTests
{
    private const string Code = """
        using System;
        using System.Text;

        namespace Demo;

        #region R1
        public class Generated
        {
            public string Stamp = "2026-11-26T10:00:00";
            public int Value = 42;
        }
        #endregion

        #region R2
        public class Other { }
        #endregion
        """;

    [Test]
    public Task RegionWithoutVolatileLines() =>
        Snap(Code)
            .Split()
            .Exclude(l => l.Contains("Stamp", StringComparison.Ordinal))
            .From(l => l.Contains("#region R1", StringComparison.Ordinal))
            .To(l => l.Contains("#endregion", StringComparison.Ordinal));
}
