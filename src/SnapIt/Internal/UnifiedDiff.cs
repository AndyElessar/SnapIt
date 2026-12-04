using System.Globalization;

namespace SnapIt.Internal;

/// <summary>Writes the result of <see cref="LineDiff"/> as unified diff hunks (design.md §11.4).</summary>
internal static class UnifiedDiff
{
    /// <summary>
    /// The hunks, one output line at a time and without newlines: <c>@@ -start,count +start,count @@</c>,
    /// then lines that start with a space, <c>-</c> or <c>+</c>. Nothing when there is no change.
    /// </summary>
    public static IEnumerable<string> Format(IReadOnlyList<DiffLine> lines, int context = 3)
    {
        int position = 0;   // Everything before this is done
        int oldLine = 0;    // Lines of the expected side before position
        int newLine = 0;    // Lines of the received side before position
        while (true)
        {
            int change = position;
            while (change < lines.Count && lines[change].Kind == DiffKind.Same)
            {
                change++;
            }

            if (change == lines.Count)
            {
                yield break;
            }

            int start = Math.Max(position, change - context);
            oldLine += start - position;
            newLine += start - position;

            // The hunk goes on while the next change is at most 2 × context equal lines away
            int end = change;
            int same = 0;
            for (int i = change; i < lines.Count && same <= 2 * context; i++)
            {
                if (lines[i].Kind == DiffKind.Same)
                {
                    same++;
                }
                else
                {
                    same = 0;
                    end = i + 1;
                }
            }

            end = Math.Min(lines.Count, end + context);

            int oldCount = 0;
            int newCount = 0;
            for (int i = start; i < end; i++)
            {
                oldCount += lines[i].Kind == DiffKind.Added ? 0 : 1;
                newCount += lines[i].Kind == DiffKind.Removed ? 0 : 1;
            }

            // A side without lines gives the line before the hunk
            int oldStart = oldCount == 0 ? oldLine : oldLine + 1;
            int newStart = newCount == 0 ? newLine : newLine + 1;
            yield return string.Create(
                CultureInfo.InvariantCulture, $"@@ -{oldStart},{oldCount} +{newStart},{newCount} @@");

            for (int i = start; i < end; i++)
            {
                yield return lines[i].ToString();
            }

            oldLine += oldCount;
            newLine += newCount;
            position = end;
        }
    }
}
