using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace SnapIt.Generator;

/// <summary>SNAP007: finds intercepted calls that would use the same snapshot file.</summary>
internal static class NameCollisions
{
    /// <summary>Returns each colliding call with the earlier call it collides with, in a stable order.</summary>
    public static IEnumerable<(SnapCall Call, SnapCall Other)> Find(ImmutableArray<SnapCall> calls, ProjectSettings settings)
    {
        // File names are compared ignoring case: Windows and macOS file systems ignore it
        IEnumerable<IGrouping<string, SnapCall>> groups = calls
            .Where(c => c.StaticName is not null)
            // The target framework is part of the file name when the call has one file for each
            .GroupBy(c => DirectoryKey(c, settings) + "|" + c.StaticName + settings.TargetFrameworkPart(c), StringComparer.OrdinalIgnoreCase);

        foreach (IGrouping<string, SnapCall> group in groups)
        {
            SnapCall[] ordered = [.. group.OrderBy(c => c.FilePath, StringComparer.Ordinal).ThenBy(c => c.Span.Start)];
            for (int i = 1; i < ordered.Length; i++)
            {
                SnapCall call = ordered[i];

                // SNAP003 already reports unnamed calls in the same method
                SnapCall? other = ordered.Take(i).FirstOrDefault(earlier =>
                    !(earlier.MethodKey == call.MethodKey && earlier.IsUnnamedTestCall && call.IsUnnamedTestCall));
                if (other is not null)
                {
                    yield return (call, other);
                }
            }
        }
    }

    /// <summary>
    /// Identifies the snapshot directory the way the runtime resolves it (design.md §7.2), without
    /// touching the file system. Paths that are written differently but mean the same directory are
    /// not matched; the runtime check covers those.
    /// </summary>
    private static string DirectoryKey(SnapCall call, ProjectSettings settings)
    {
        string key = Normalize(call.Directory);
        if (settings.GlobalDirectory is not null && settings.ProjectDirectory.Length > 0)
        {
            // The global directory keeps the class file's location inside the project
            string project = Normalize(settings.ProjectDirectory);
            bool inside = key.Equals(project, StringComparison.OrdinalIgnoreCase)
                || key.StartsWith(project + "/", StringComparison.OrdinalIgnoreCase);
            key = "global|" + Normalize(settings.GlobalDirectory) + "|" + (inside ? key : project);
        }

        // The class and method options are appended in order
        return call.LocalDirectories.Aggregate(key, (current, local) => current + "|" + Normalize(local));
    }

    private static string Normalize(string path) => path.Replace('\\', '/').TrimEnd('/');
}
