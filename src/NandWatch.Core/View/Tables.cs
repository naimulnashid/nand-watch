using System.Globalization;

namespace NandWatch.Core.View;

/// <summary>
/// Which column a table is sorted by, and which way (rulebook: components,
/// "Table"). The same rules as reference/web/tableRules.ts, one for one.
/// </summary>
public sealed record Sort(string Key, bool Desc)
{
    /// <summary>The arrow beside the sorted column's header.</summary>
    public string Mark => Desc ? "↓" : "↑";

    /// <summary>
    /// The sort after a click on a header. The active column flips. A new one
    /// starts the way it reads best: names A to Z, magnitudes largest first.
    /// </summary>
    public Sort Next(string key, bool numeric) => key == Key ? this with { Desc = !Desc } : new Sort(key, numeric);
}

public static class Tables
{
    /// <summary>Text as a person reads it: "App 2" before "App 10", case and accents ignored.</summary>
    private static readonly Comparer<object> Natural = Comparer<object>.Create((a, b) => a is string x && b is string y
        ? CultureInfo.InvariantCulture.CompareInfo.Compare(x, y, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.NumericOrdering)
        : Comparer<object>.Default.Compare(a, b));

    /// <summary>
    /// A sorted copy. Rows with no value go last in BOTH directions: an empty
    /// cell is never the largest or the first. Equal rows keep their order.
    /// A column's values are all text or all of one comparable type.
    /// </summary>
    public static List<T> Rows<T>(IEnumerable<T> rows, Func<T, object?> value, bool desc)
    {
        var keyed = rows.Select(row => (Row: row, Value: value(row) is string { Length: 0 } ? null : value(row))).ToList();
        var full = keyed.Where(k => k.Value is not null);
        var sorted = desc ? full.OrderByDescending(k => k.Value!, Natural) : full.OrderBy(k => k.Value!, Natural);
        return [.. sorted.Concat(keyed.Where(k => k.Value is null)).Select(k => k.Row)];
    }
}
