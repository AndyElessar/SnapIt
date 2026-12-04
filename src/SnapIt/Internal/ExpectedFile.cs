namespace SnapIt.Internal;

/// <summary>
/// Opens the expected file without asking first whether it exists, which saves a file system call on
/// every snapshot (design.md §8).
/// </summary>
internal static class ExpectedFile
{
    /// <summary>Returns null when the file, or its directory, does not exist.</summary>
    public static T? Open<T>(string path, Func<string, T> open)
        where T : class
    {
        try
        {
            return open(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
