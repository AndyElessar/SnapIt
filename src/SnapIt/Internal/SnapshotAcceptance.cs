using System.ComponentModel;

namespace SnapIt.Internal;

/// <summary>
/// Whether this test run accepts snapshots that differ or have no expected file (design.md §8):
/// the <c>--snapit-accept</c> option or the <c>SNAPIT_ACCEPT</c> environment variable, and never on a
/// CI server.
/// </summary>
/// <remarks>Used by generated code. Not intended to be called by users directly.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class SnapshotAcceptance
{
    private static readonly bool ByEnvironment = IsTrue("SNAPIT_ACCEPT");
    private static readonly bool OnCi = IsTrue("CI") || IsTrue("TF_BUILD");
    private static readonly AsyncLocal<(bool Requested, bool OnCi)?> TestOverride = new();
    private static volatile bool _byOption;

    /// <summary>Called by the generated testing platform hook when <c>--snapit-accept</c> is given.</summary>
    public static void Enable() => _byOption = true;

    /// <summary>The switch is on and this is not a CI server.</summary>
    internal static bool IsOn => Current is (Requested: true, OnCi: false);

    /// <summary>The switch is on, but a CI server never accepts.</summary>
    internal static bool IsIgnoredOnCi => Current is (Requested: true, OnCi: true);

    /// <summary>
    /// Replaces the process-wide state for the current async flow, so a test can turn the switch on
    /// without changing the tests that run next to it. Null goes back to the real state.
    /// </summary>
    internal static void Override((bool Requested, bool OnCi)? state) => TestOverride.Value = state;

    private static (bool Requested, bool OnCi) Current => TestOverride.Value ?? (_byOption || ByEnvironment, OnCi);

    private static bool IsTrue(string variable) => IsTrueValue(Environment.GetEnvironmentVariable(variable));

    /// <summary>The values of an environment variable that turn a switch on: <c>1</c> and <c>true</c> in any casing.</summary>
    internal static bool IsTrueValue(string? value) =>
        value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
}
