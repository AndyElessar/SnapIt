using System.Buffers;
using System.IO.Enumeration;

namespace SnapIt.Tool;

/// <summary>The received file of a snapshot and the expected file next to it (design.md §11.1).</summary>
internal readonly record struct SnapshotPair(string ReceivedPath, string ExpectedPath)
{
    /// <summary>How much of a file is searched for a NUL byte, as git does.</summary>
    private const int SniffLength = 8000;

    private static readonly SearchValues<char> ExtensionChars =
        SearchValues.Create("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz");

    /// <summary>The snapshot name: the file name without <c>.received</c> and the extension.</summary>
    public string Name => Path.GetFileName(ReceivedPath)[..^(".received".Length + Path.GetExtension(ReceivedPath).Length)];

    /// <summary>
    /// Whether the snapshot is diffed as bytes (design.md §11.1). <c>.bin</c> is binary, and
    /// <c>.txt</c> and <c>.json</c> are text. A file with an extension from <c>WithExtension</c> does
    /// not say what it is, so a NUL byte at the start of either file makes it binary.
    /// </summary>
    public bool IsBinary() => Path.GetExtension(ReceivedPath).ToLowerInvariant() switch
    {
        ".bin" => true,
        ".txt" or ".json" => false,
        _ => HasNulByte(ReceivedPath) || HasNulByte(ExpectedPath),
    };

    private static bool HasNulByte(string path)
    {
        if (!File.Exists(path))
        {
            return false;   // A new snapshot has no expected file
        }

        using FileStream file = File.OpenRead(path);
        byte[] start = new byte[SniffLength];
        return start.AsSpan(0, file.ReadAtLeast(start, SniffLength, throwOnEndOfStream: false)).Contains((byte)0);
    }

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
                "(*.received.<extension> or *.expected.<extension>, where the extension is letters and digits).");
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

    /// <summary>
    /// The snapshot a file belongs to, from the end of its name: <c>.received</c> or <c>.expected</c>,
    /// then an extension of letters and digits (any, because of <c>WithExtension</c>).
    /// </summary>
    private static bool TryParse(string path, out SnapshotPair pair, out bool isReceived)
    {
        string extension = Path.GetExtension(path);
        if (extension.Length > 1 && !extension.AsSpan(1).ContainsAnyExcept(ExtensionChars))
        {
            string stem = path[..^extension.Length];
            foreach (string kind in (ReadOnlySpan<string>)[".received", ".expected"])
            {
                // Something must come before it: the snapshot name
                if (stem.EndsWith(kind, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(stem).Length > kind.Length)
                {
                    string prefix = stem[..^kind.Length];
                    isReceived = kind == ".received";
                    pair = new SnapshotPair(
                        isReceived ? path : prefix + ".received" + extension,
                        isReceived ? prefix + ".expected" + extension : path);
                    return true;
                }
            }
        }

        pair = default;
        isReceived = false;
        return false;
    }
}
