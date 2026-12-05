using SnapIt.Internal;

namespace SnapIt.Tool;

/// <summary>
/// The <c>snapit</c> commands (design.md §11). Touches no console and no process state, so tests
/// can call it directly.
/// </summary>
internal static class App
{
    private const int Success = 0;
    private const int Differences = 1;
    private const int Error = 2;

    private const string Usage =
        """
        Usage:
          snapit diff [--filter <pattern>] [path...]     Show how received snapshots differ from expected ones
          snapit accept [--filter <pattern>] [path...]   Rename received snapshots to expected, replacing the expected files

        path is a directory, searched recursively except for bin/ and obj/, or one received or
        expected file. The default is the current directory.

        --filter keeps the snapshots whose name matches the pattern, for example "OrderTests.*".
        The name is the file name without .received.txt, .received.json or .received.bin.
        * matches any number of characters and ? matches one. Case is ignored.

        Exit codes: 0 no differences, 1 differences found, 2 usage or IO error

        """;

    /// <summary>Color only on a terminal, and not when <c>NO_COLOR</c> has a value (no-color.org).</summary>
    public static bool UseColor(bool outputRedirected, string? noColor) =>
        !outputRedirected && string.IsNullOrEmpty(noColor);

    /// <returns>The exit code.</returns>
    public static int Run(
        ReadOnlySpan<string> args, TextWriter output, TextWriter error, bool color, string currentDirectory)
    {
        try
        {
            if (args.ContainsAny("-h", "--help"))
            {
                output.Write(Usage);
                return Success;
            }

            (string command, List<string> paths, string? filter) = Parse(args, currentDirectory);
            List<SnapshotPair> pairs = SnapshotPair.Find(paths, filter);
            if (pairs.Count == 0)
            {
                output.WriteLine("No received files found.");
                return Success;
            }

            return command == "diff" ? Diff(pairs, new StyledWriter(output, color)) : Accept(pairs, output);
        }
        catch (UsageException exception)
        {
            error.WriteLine("snapit: " + exception.Message);
            error.WriteLine();
            error.Write(Usage);
            return Error;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine("snapit: " + exception.Message);
            return Error;
        }
    }

    /// <summary>The command, the full paths (the current directory when none is given) and the <c>--filter</c> pattern.</summary>
    private static (string Command, List<string> Paths, string? Filter) Parse(
        ReadOnlySpan<string> args, string currentDirectory)
    {
        if (args.IsEmpty)
        {
            throw new UsageException("A command is required.");
        }

        string command = args[0];
        if (command is not ("diff" or "accept"))
        {
            throw new UsageException($"Unknown command '{command}'.");
        }

        List<string> paths = [];
        string? filter = null;
        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--filter")
            {
                if (filter is not null)
                {
                    throw new UsageException("--filter can only be given once.");
                }

                if (++i == args.Length || args[i].Length == 0)
                {
                    throw new UsageException("--filter needs a pattern.");
                }

                filter = args[i];
            }
            else if (arg.StartsWith('-'))
            {
                throw new UsageException($"Unknown option '{arg}'.");
            }
            else if (string.IsNullOrWhiteSpace(arg))
            {
                throw new UsageException("The path is empty.");
            }
            else
            {
                paths.Add(Path.GetFullPath(arg, currentDirectory));
            }
        }

        if (paths.Count == 0)
        {
            paths.Add(currentDirectory);
        }

        return (command, paths, filter);
    }

    private static int Diff(List<SnapshotPair> pairs, StyledWriter writer)
    {
        bool different = false;
        for (int i = 0; i < pairs.Count; i++)
        {
            if (i > 0)
            {
                writer.Line("");
            }

            different |= pairs[i].IsBinary ? BinaryDiff.Write(pairs[i], writer) : DiffText(pairs[i], writer);
        }

        return different ? Differences : Success;
    }

    /// <returns>Whether the two files differ; a new snapshot always does.</returns>
    private static bool DiffText(SnapshotPair pair, StyledWriter writer)
    {
        string received = File.ReadAllText(pair.ReceivedPath);
        bool isNew = !File.Exists(pair.ExpectedPath);
        string expected = isNew ? "" : File.ReadAllText(pair.ExpectedPath);

        writer.Line($"--- expected: {pair.ExpectedPath}{(isNew ? " (new snapshot)" : "")}", StyledWriter.Bold);
        writer.Line($"+++ received: {pair.ReceivedPath}", StyledWriter.Bold);

        bool different = isNew;
        foreach (string line in UnifiedDiff.Format(LineDiff.Compute(expected, received)))
        {
            different = true;
            writer.Line(line, line[0] switch
            {
                '@' => StyledWriter.Cyan,
                '-' => StyledWriter.Red,
                '+' => StyledWriter.Green,
                _ => null,
            });
        }

        if (!different)
        {
            writer.Line("identical");
        }

        return different;
    }

    private static int Accept(List<SnapshotPair> pairs, TextWriter output)
    {
        foreach (SnapshotPair pair in pairs)
        {
            File.Move(pair.ReceivedPath, pair.ExpectedPath, overwrite: true);
            output.WriteLine("accepted: " + pair.ExpectedPath);
        }

        return Success;
    }
}

/// <summary>A mistake in the command line; reported with the usage.</summary>
internal sealed class UsageException(string message) : Exception(message);
