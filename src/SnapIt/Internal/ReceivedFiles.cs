using System.Collections.Concurrent;

namespace SnapIt.Internal;

/// <summary>
/// Knows which received files exist, so a matching snapshot does not ask the file system
/// (design.md §8). Each snapshot directory is listed once, on its first snapshot; after that only
/// the files written by this run are added.
/// </summary>
internal static class ReceivedFiles
{
    // Directory -> names of its received files
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> Directories = new();

    /// <summary>Call before writing the received file of <paramref name="target"/>.</summary>
    public static void Add(SnapshotTarget target) =>
        In(target.Directory).TryAdd(Path.GetFileName(target.ReceivedPath), 0);

    /// <summary>Deletes the received file left by an earlier run, or by an earlier snapshot of this run.</summary>
    public static void Delete(SnapshotTarget target)
    {
        string path = target.ReceivedPath;
        if (In(target.Directory).TryRemove(Path.GetFileName(path), out _))
        {
            File.Delete(path);
        }
    }

    private static ConcurrentDictionary<string, byte> In(string directory) => Directories.GetOrAdd(directory, List);

    private static ConcurrentDictionary<string, byte> List(string directory)
    {
        ConcurrentDictionary<string, byte> files = new(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(directory))
        {
            foreach (string path in Directory.EnumerateFiles(directory, "*.received.*"))
            {
                files.TryAdd(Path.GetFileName(path), 0);
            }
        }

        return files;
    }
}
