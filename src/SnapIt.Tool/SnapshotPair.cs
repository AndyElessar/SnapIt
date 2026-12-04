namespace SnapIt.Tool;

/// <summary>The received file of a snapshot and the expected file next to it (design.md §11.1).</summary>
internal readonly record struct SnapshotPair(string ReceivedPath, string ExpectedPath, bool IsBinary)
{
    /// <summary>
    /// The snapshots under a directory that have a received file, or the one snapshot a received or
    /// expected file belongs to. Empty when there is no received file.
    /// </summary>
    public static List<SnapshotPair> Find(string path)
    {
        List<SnapshotPair> pairs = [];
        if (Directory.Exists(path))
        {
            Search(path, pairs);
            pairs.Sort((x, y) => string.CompareOrdinal(x.ReceivedPath, y.ReceivedPath));
        }
        else if (!TryParse(path, out SnapshotPair pair, out _))
        {
            throw new UsageException(
                $"'{path}' is not a directory or a snapshot file " +
                "(*.received.txt, *.expected.txt, *.received.bin, *.expected.bin).");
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
        foreach (string extension in (ReadOnlySpan<string>)[".txt", ".bin"])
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
