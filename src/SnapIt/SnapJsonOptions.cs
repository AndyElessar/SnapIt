namespace SnapIt;

/// <summary>Options of <c>SnapJson(...)</c> (design.md §5.1).</summary>
[Flags]
public enum SnapJsonOptions
{
    /// <summary>Properties keep the order of the input.</summary>
    None = 0,

    /// <summary>
    /// Sorts the properties of every object by name (ordinal), also in nested objects and in objects
    /// inside arrays. Array elements keep their order. Properties with the same name keep their
    /// relative order.
    /// </summary>
    SortKeys = 1,
}
