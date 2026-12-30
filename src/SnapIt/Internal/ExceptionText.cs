using System.Text;

namespace SnapIt.Internal;

/// <summary>
/// The text of an exception snapshot (design.md §5.6): the type and the message of the exception and
/// of its inner exceptions, without the stack trace.
/// </summary>
internal static class ExceptionText
{
    /// <summary>Starts the line of an inner exception, as in <see cref="Exception.ToString"/>.</summary>
    private const string Arrow = "---> ";

    public static string Format(Exception exception)
    {
        StringBuilder text = new();
        Append(text, exception, depth: 0);
        return text.ToString();
    }

    /// <summary>
    /// Writes an exception and the exceptions below it. The chain of <see cref="Exception.InnerException"/>
    /// can be long, so it is a loop. Only the inner exceptions of an <see cref="AggregateException"/> recurse.
    /// </summary>
    private static void Append(StringBuilder text, Exception exception, int depth)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException, depth++)
        {
            AppendOne(text, current, depth);

            if (current is AggregateException aggregate)
            {
                foreach (Exception inner in aggregate.InnerExceptions)
                {
                    Append(text, inner, depth + 1);
                }

                return;
            }
        }
    }

    /// <summary>Writes the type and the message of one exception.</summary>
    private static void AppendOne(StringBuilder text, Exception exception, int depth)
    {
        // Each level is 2 spaces deeper. The other lines of a message start below the type name.
        int indent = 0;
        if (depth > 0)
        {
            text.Append('\n').Append(' ', depth * 2).Append(Arrow);
            indent = depth * 2 + Arrow.Length;
        }

        // Type.ToString(), as Exception.ToString() does. FullName has the assembly version of generic arguments.
        text.Append(exception.GetType());

        string? message = exception.Message;
        if (!string.IsNullOrEmpty(message))
        {
            text.Append(": ");
            AppendLines(text, message, indent);
        }
    }

    /// <summary>
    /// Writes every line ending (<c>\r\n</c>, <c>\n</c> or <c>\r</c>) as <c>\n</c>, and the indent
    /// before each line that has text. An empty line stays empty: an editor that removes spaces at
    /// the end of a line must not change an expected file.
    /// </summary>
    private static void AppendLines(StringBuilder text, ReadOnlySpan<char> message, int indent)
    {
        while (true)
        {
            int end = message.IndexOfAny('\r', '\n');
            if (end < 0)
            {
                text.Append(message);
                return;
            }

            text.Append(message[..end]).Append('\n');
            bool isCrLf = message[end] == '\r' && end + 1 < message.Length && message[end + 1] == '\n';
            message = message[(end + (isCrLf ? 2 : 1))..];

            if (message.Length > 0 && message[0] is not ('\r' or '\n'))
            {
                text.Append(' ', indent);
            }
        }
    }
}
