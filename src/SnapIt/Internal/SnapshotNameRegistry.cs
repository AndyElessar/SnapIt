using System.Collections.Concurrent;

namespace SnapIt.Internal;

/// <summary>
/// Finds snapshots of different tests that end up with the same file (design.md §8). File names lose
/// information: unsafe characters become '_', values are cut at 50 chars, and file systems on Windows
/// and macOS ignore case. Each snapshot file therefore remembers the raw name it was created for.
/// </summary>
/// <remarks>
/// The check is deterministic and does not depend on timing. A retried or repeated test has the same
/// raw name, so running a snapshot again is never an error.
/// </remarks>
internal static class SnapshotNameRegistry
{
    // Case-insensitive on every OS, so a collision on Windows is also found on Linux
    private static readonly ConcurrentDictionary<string, string> RawNames = new(StringComparer.OrdinalIgnoreCase);

    public static void Register(SnapshotTarget target)
    {
        string path = Path.GetFullPath(target.ExpectedPath);
        string raw = target.RawName;
        string existing = RawNames.GetOrAdd(path, raw);
        if (existing != raw)
        {
            throw new SnapshotConfigurationException(
                $"Two snapshots use the same file '{target.Name}': '{existing}' and '{raw}'.{Environment.NewLine}" +
                "File names replace characters other than letters, digits and . _ - + = with '_', cut values at 50 characters, " +
                "and ignore case. Use WithCaseName(...) or WithName(...) to give each snapshot its own name; " +
                "in a parameterized test, build the case name from the parameters.");
        }
    }
}
