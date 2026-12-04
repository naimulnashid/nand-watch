namespace NandWatch.Core.View;

/// <summary>One thing a donut can show. <c>Color</c> is the item's own colour, never one by rank.</summary>
public sealed record DonutItem(string Id, string Name, double Value, string Color, bool HasPage = true);

/// <summary>A drawn slice. <c>Remainder</c> marks "Others", the only slice that is not one item.</summary>
public sealed record DonutSlice(string Id, string Name, double Value, string Color, double Share, bool Remainder, int Count, bool HasPage);

/// <summary>
/// Slice arithmetic for the donut (rulebook: components, "Donut"). The same
/// rules as reference/web/donutRules.ts: the top <see cref="MaxSlices"/> items get
/// a slice each and the tail is summed into one neutral remainder, so shares
/// still add to 100% of the whole total.
/// </summary>
public static class Donut
{
    public const int MaxSlices = 9;
    public const string OthersId = "__others__";

    public static (List<DonutSlice> Slices, double Total, int ItemCount) Slices(
        IEnumerable<DonutItem> items, string othersColor, int max = MaxSlices, string othersName = "Others")
    {
        var ranked = items.Where(i => i.Value > 0).OrderByDescending(i => i.Value).ToList();
        var total = ranked.Sum(i => i.Value);
        if (ranked.Count == 0 || total <= 0) return ([], 0, 0);

        // At exactly max + 1 items a remainder would stand for one item,
        // hiding its name and saving no room, so that case shows them all.
        var collapse = ranked.Count > max + 1;
        var shown = collapse ? ranked.Take(max) : ranked;
        var rest = collapse ? ranked.Skip(max).ToList() : [];

        var slices = shown.Select(i => new DonutSlice(i.Id, i.Name, i.Value, i.Color, i.Value / total * 100, false, 1, i.HasPage)).ToList();
        if (rest.Count > 0)
        {
            var value = rest.Sum(i => i.Value);
            slices.Add(new DonutSlice(OthersId, othersName, value, othersColor, value / total * 100, true, rest.Count, false));
        }
        return (slices, total, ranked.Count);
    }

    /// <summary>
    /// Start and sweep of each slice in degrees, clockwise from twelve o'clock,
    /// with <paramref name="gapDegrees"/> of space between neighbours.
    /// </summary>
    public static List<(double Start, double Sweep)> Angles(IReadOnlyList<DonutSlice> slices, double gapDegrees = 1.2)
    {
        var angles = new List<(double, double)>(slices.Count);
        var gap = slices.Count > 1 ? gapDegrees : 0;
        var at = 0.0;
        foreach (var s in slices)
        {
            var span = s.Share / 100 * 360;
            angles.Add((at + gap / 2, Math.Max(0, span - gap)));
            at += span;
        }
        return angles;
    }
}
