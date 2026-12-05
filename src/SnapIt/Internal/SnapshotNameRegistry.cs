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
    private static readonly ConcurrentDictionary<string, (string RawName, SnapshotFormat Format, string Extension)> Snapshots = new(StringComparer.OrdinalIgnoreCase);

    public static void Register(SnapshotTarget target)
    {
        // Without the extension: a name belongs to one snapshot, text, JSON or binary (design.md §4)
        string path = Path.GetFullPath(Path.Combine(target.Directory, target.Name));
        string raw = target.RawName;
        (string existing, SnapshotFormat existingFormat, string existingExtension) =
            Snapshots.GetOrAdd(path, (raw, target.Format, target.Extension));
        if (existing == raw && existingFormat != target.Format)
        {
            throw new SnapshotConfigurationException(
                $"The name '{target.Name}' is used by both a {Describe(existingFormat)} snapshot and a {Describe(target.Format)} snapshot. " +
                "Use WithCaseName(...) or WithName(...) to give each snapshot its own name.");
        }

        // The file system ignores case on Windows and macOS, so the extensions are compared that way too
        if (existing == raw && !existingExtension.Equals(target.Extension, StringComparison.OrdinalIgnoreCase))
        {
            throw new SnapshotConfigurationException(
                $"The name '{target.Name}' is used by snapshots with the extensions '{existingExtension}' and '{target.Extension}'. " +
                "Use WithCaseName(...) or WithName(...) to give each snapshot its own name.");
        }

        if (existing != raw)
        {
            throw new SnapshotConfigurationException(
                $"Two snapshots use the same file '{target.Name}': '{existing}' and '{raw}'.{Environment.NewLine}" +
                "File names replace characters other than letters, digits and . _ - + = with '_', cut values at 50 characters, " +
                "and ignore case. Use WithCaseName(...) or WithName(...) to give each snapshot its own name; " +
                "in a parameterized test, build the case name from the parameters.");
        }
    }

    private static string Describe(SnapshotFormat format) => format switch
    {
        SnapshotFormat.Json => "JSON",
        SnapshotFormat.Binary => "binary",
        _ => "text",
    };
}
