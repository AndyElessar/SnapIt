using System.Globalization;

namespace SnapIt.Internal;

/// <summary>
/// Sets <see cref="CultureInfo.CurrentCulture"/> to the invariant culture until it is disposed, so
/// <c>ToString()</c> calls in between do not depend on the machine (design.md §5.3).
/// </summary>
internal readonly struct InvariantCultureScope : IDisposable
{
    private readonly CultureInfo _previous;

    private InvariantCultureScope(CultureInfo previous) => _previous = previous;

    public static InvariantCultureScope Enter()
    {
        InvariantCultureScope scope = new(CultureInfo.CurrentCulture);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        return scope;
    }

    public void Dispose() => CultureInfo.CurrentCulture = _previous;
}
