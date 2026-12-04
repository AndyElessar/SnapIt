namespace SnapIt.Tool;

/// <summary>Writes lines, with ANSI styles when color is on (design.md §11.2).</summary>
internal sealed class StyledWriter(TextWriter output, bool color)
{
    public const string Bold = "\e[1m";
    public const string Red = "\e[31m";
    public const string Green = "\e[32m";
    public const string Cyan = "\e[36m";
    private const string Reset = "\e[0m";

    public void Line(string text, string? style = null) =>
        output.WriteLine(color && style is not null ? style + text + Reset : text);
}
