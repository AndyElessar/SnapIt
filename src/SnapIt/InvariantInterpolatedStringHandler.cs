using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace SnapIt;

/// <summary>
/// Formats the interpolated string passed to <c>Snap($"...")</c> with
/// <see cref="CultureInfo.InvariantCulture"/>, so the snapshot does not depend on the culture of the
/// machine (design.md §5.3).
/// </summary>
/// <remarks>
/// The compiler creates this type in the caller's code, so it must be public. It is not meant to be
/// used directly. Every member forwards to a <see cref="DefaultInterpolatedStringHandler"/>.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
[InterpolatedStringHandler]
public ref struct InvariantInterpolatedStringHandler
{
    private DefaultInterpolatedStringHandler _handler;

    public InvariantInterpolatedStringHandler(int literalLength, int formattedCount) =>
        _handler = new DefaultInterpolatedStringHandler(literalLength, formattedCount, CultureInfo.InvariantCulture);

    public void AppendLiteral(string value) => _handler.AppendLiteral(value);

    // Values that are not IFormattable (records, for example) are formatted with their own
    // ToString(), which reads CurrentCulture. It is set to the invariant culture during the call.

    public void AppendFormatted<T>(T value) => AppendFormatted(value, 0, null);

    public void AppendFormatted<T>(T value, string? format) => AppendFormatted(value, 0, format);

    public void AppendFormatted<T>(T value, int alignment) => AppendFormatted(value, alignment, null);

    public void AppendFormatted<T>(T value, int alignment, string? format)
    {
        CultureInfo culture = UseInvariantCulture();
        try
        {
            _handler.AppendFormatted(value, alignment, format);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    public void AppendFormatted(object? value, int alignment = 0, string? format = null) =>
        AppendFormatted<object?>(value, alignment, format);

    public void AppendFormatted(scoped ReadOnlySpan<char> value) => _handler.AppendFormatted(value);

    public void AppendFormatted(scoped ReadOnlySpan<char> value, int alignment = 0, string? format = null) =>
        _handler.AppendFormatted(value, alignment, format);

    public void AppendFormatted(string? value) => _handler.AppendFormatted(value);

    public void AppendFormatted(string? value, int alignment = 0, string? format = null) =>
        _handler.AppendFormatted(value, alignment, format);

    /// <summary>Returns the formatted text and returns the pooled buffer.</summary>
    internal string ToStringAndClear() => _handler.ToStringAndClear();

    /// <summary>Sets the invariant culture and returns the previous one, to restore afterwards.</summary>
    private static CultureInfo UseInvariantCulture()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        return culture;
    }
}
