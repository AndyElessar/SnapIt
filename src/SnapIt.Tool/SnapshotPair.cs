using System.IO.Enumeration;

namespace SnapIt.Tool;

/// <summary>The received file of a snapshot and the expected file next to it (design.md §11.1).</summary>
internal readonly record struct SnapshotPair(string ReceivedPath, string ExpectedPath, bool IsBinary)
{
    /// <summary>The extensions of snapshot files: text, JSON (<c>SnapJson</c>) and binary (<c>SnapBinary</c>).</summary>
    private static readonly string[] Extensions = [".txt", ".json", ".bin"];

    /// <summary>The snapshot name: the file name without <c>.received</c> and the extension.</summary>
    public string Name => Path.GetFileName(ReceivedPath)[..^(".received".Length + Path.GetExtension(ReceivedPath).Length)];

    /// <summary>
    /// The snapshots of all paths that have a received file, in the order of their paths. A snapshot
    /// that several paths reach is given once. With a filter, only the snapshots whose name matches
    /// it (<c>*</c> and <c>?</c>, the whole name, ignoring case).
    /// </summary>
    public static List<SnapshotPair> Find(List<string> paths, string? filter)
    {
        // Ignoring case on every OS, as the run-time name registry of the core does
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<SnapshotPair> pairs = [];
        foreach (string path in paths)
        {
            foreach (SnapshotPair pair in Find(path))
            {
                bool matches = filter is null || FileSystemName.MatchesSimpleExpression(filter, pair.Name, ignoreCase: true);
                if (matches && seen.Add(pair.ReceivedPath))
                {
                    pairs.Add(pair);
                }
            }
        }

        pairs.Sort((x, y) => string.CompareOrdinal(x.ReceivedPath, y.ReceivedPath));
        return pairs;
    }

    /// <summary>
    /// The snapshots under a directory that have a received file, or the one snapshot a received or
    /// expected file belongs to. Empty when there is no received file.
    /// </summary>
    private static List<SnapshotPair> Find(string path)
    {
        List<SnapshotPair> pairs = [];
        if (Directory.Exists(path))
        {
            Search(path, pairs);
        }
        else if (!TryParse(path, out SnapshotPair pair, out _))
        {
            throw new UsageException(
                $"'{path}' is not a directory or a snapshot file " +
                "(*.received.* or *.expected.*, ending in .txt, .json or .bin).");
        }
        else if (File.Exists(pair.ReceivedPath))
        {
            pairs.Add(pair);
        }

        return pairs;
    }

    private static void Search(string directory, List<SnapshotPair> pairs)
    {
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (TryParse(file, out SnapshotPair pair, out bool isReceived) && isReceived)
            {
                pairs.Add(pair);
            }
        }

        foreach (string subdirectory in Directory.EnumerateDirectories(directory))
        {
            string name = Path.GetFileName(subdirectory);
            if (!name.Equals("bin", StringComparison.OrdinalIgnoreCase) &&
                !name.Equals("obj", StringComparison.OrdinalIgnoreCase))
            {
                Search(subdirectory, pairs);
            }
        }
    }

    /// <summary>The snapshot a file belongs to, from the end of its name.</summary>
    private static bool TryParse(string path, out SnapshotPair pair, out bool isReceived)
    {
        foreach (string extension in Extensions)
        {
            foreach (string kind in (ReadOnlySpan<string>)[".received", ".expected"])
            {
                if (path.EndsWith(kind + extension, StringComparison.OrdinalIgnoreCase))
                {
                    string prefix = path[..^(kind.Length + extension.Length)];
                    isReceived = kind == ".received";
                    pair = new SnapshotPair(
                        isReceived ? path : prefix + ".received" + extension,
                        isReceived ? prefix + ".expected" + extension : path,
                        IsBinary: extension == ".bin");
                    return true;
                }
            }
        }

        pair = default;
        isReceived = false;
        return false;
    }
}
