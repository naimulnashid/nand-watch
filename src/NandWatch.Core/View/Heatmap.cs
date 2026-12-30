namespace NandWatch.Core.View;

public sealed record HeatmapCell(string Date, long Total, bool Known, bool Hidden, int Column, int Row);

public sealed record HeatmapBlock(
    IReadOnlyList<HeatmapCell> Cells,
    IReadOnlyList<(string Label, int Column)> Months,
    string First,
    string Last,
    long Peak,
    long Total,
    int ActiveDays);

/// <summary>
/// How a day's value picks its step. <c>Even</c>: fifths of the peak, the
/// default. <c>Root</c>: fifths of its square root, for a measure whose
/// heaviest day is many times an ordinary one (bytes), where fifths leave
/// nearly every day on the palest step. Neither caps: the top step is the peak.
/// </summary>
public enum HeatmapScale { Even, Root }

/// <summary>One legend step: how many recorded days it holds, and the values it covers (over <c>Above</c>, up to <c>UpTo</c>). Step 0 is the recorded zeros.</summary>
public sealed record HeatmapStep(int Level, int Days, long Above, long UpTo);

/// <summary>
/// Calendar arithmetic for the activity heat map (rulebook: components,
/// "Heat map"). The same rules as reference/web/heatmapRules.ts, one for one, so a
/// day lands in the same cell on every platform.
/// </summary>
/// <remarks>
/// The card is one block of <see cref="Weeks"/> week columns ending this week.
/// The expanded page is more blocks of the same width stacked oldest first, so
/// the newest is at the bottom and cells never shrink as history grows.
/// </remarks>
public static class Heatmap
{
    /// <summary>Six months per block.</summary>
    public const int Weeks = 26;

    /// <summary>The house default: weeks start on Saturday.</summary>
    public const DayOfWeek DefaultWeekStart = DayOfWeek.Saturday;

    private static readonly string[] DayNames = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
    private static readonly string[] MonthNames = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    public static DateOnly LocalToday() => DateOnly.FromDateTime(DateTime.Now);

    public static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public static DateOnly Parse(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>All seven labels, first day of the week first. Show every one.</summary>
    public static string[] DayLabels(DayOfWeek weekStart = DefaultWeekStart) =>
        [.. Enumerable.Range(0, 7).Select(i => DayNames[((int)weekStart + i) % 7])];

    private static int RowOf(DateOnly d, DayOfWeek weekStart) => ((int)d.DayOfWeek - (int)weekStart + 7) % 7;

    private static DateOnly WeekStartOf(DateOnly d, DayOfWeek weekStart) => d.AddDays(-RowOf(d, weekStart));

    private static HeatmapBlock Build(IReadOnlyDictionary<string, long> byDate, DateOnly firstWeek, DateOnly today, DateOnly? from)
    {
        var cells = new List<HeatmapCell>(Weeks * 7);
        var months = new List<(string, int)>();
        long peak = 0, total = 0;
        int active = 0, lastMonth = -1;

        for (var column = 0; column < Weeks; column++)
        {
            var weekStart = firstWeek.AddDays(column * 7);
            if (weekStart > today) break;

            // Label a column by the first day it draws, so a clipped block
            // opens on that month rather than on the days it hides.
            var labelDay = from is { } f && weekStart < f ? f : weekStart;
            if (labelDay.Month != lastMonth)
            {
                months.Add((MonthNames[labelDay.Month - 1], column));
                lastMonth = labelDay.Month;
            }

            for (var row = 0; row < 7; row++)
            {
                var day = weekStart.AddDays(row);
                var date = Iso(day);
                // Before the page's first day is HIDDEN, not "no data": it is
                // outside the page, not a gap in collection.
                var hidden = day > today || (from is { } f2 && day < f2);
                var known = !hidden && byDate.ContainsKey(date);
                var value = byDate.GetValueOrDefault(date);
                if (known)
                {
                    peak = Math.Max(peak, value);
                    total += value;
                    if (value > 0) active++;
                }
                cells.Add(new HeatmapCell(date, value, known, hidden, column, row));
            }
        }

        // A block opening on a month's last week labels that month and the
        // next side by side, and the two overlap. Drop the stub.
        if (months.Count > 1 && months[1].Item2 - months[0].Item2 < 3) months.RemoveAt(0);

        var start = from is { } f3 && firstWeek < f3 ? f3 : firstWeek;
        var end = firstWeek.AddDays(Weeks * 7 - 1);
        return new HeatmapBlock(cells, months, Iso(start), Iso(end > today ? today : end), peak, total, active);
    }

    private static Dictionary<string, long> ToMap(IEnumerable<(string Date, long Total)> daily) =>
        daily.ToDictionary(d => d.Date, d => d.Total);

    /// <summary>The card: the weeks ending with the current one.</summary>
    public static HeatmapBlock Recent(IEnumerable<(string Date, long Total)> daily, DateOnly? today = null, DayOfWeek weekStart = DefaultWeekStart)
    {
        var t = today ?? LocalToday();
        return Build(ToMap(daily), WeekStartOf(t, weekStart).AddDays(-(Weeks - 1) * 7), t, null);
    }

    /// <summary>
    /// The expanded page: every block from the earliest day with data to
    /// today, oldest first. Never a date fixed in code. No data starts today.
    /// </summary>
    public static List<HeatmapBlock> Expanded(IEnumerable<(string Date, long Total)> daily, DateOnly? today = null, DayOfWeek weekStart = DefaultWeekStart)
    {
        var t = today ?? LocalToday();
        var byDate = ToMap(daily);
        var from = byDate.Count == 0 ? t : Parse(byDate.Keys.Min(StringComparer.Ordinal)!);
        var blocks = new List<HeatmapBlock>();
        for (var week = WeekStartOf(from, weekStart); week <= t; week = week.AddDays(Weeks * 7))
            blocks.Add(Build(byDate, week, t, from));
        return blocks;
    }

    /// <summary>"1 Jan - 26 Jun 2026", or both years across New Year.</summary>
    public static string BlockLabel(HeatmapBlock block)
    {
        static string Short(string iso)
        {
            var d = Parse(iso);
            return $"{d.Day} {MonthNames[d.Month - 1]}";
        }
        var y1 = block.First[..4];
        var y2 = block.Last[..4];
        return y1 == y2 ? $"{Short(block.First)} - {Short(block.Last)} {y2}" : $"{Short(block.First)} {y1} - {Short(block.Last)} {y2}";
    }

    /// <summary>Ramp step 0 to 5. 0 is a recorded zero; 1 to 5 split the range up to the peak, evenly or by its square root.</summary>
    public static int Level(long value, long max, HeatmapScale scale = HeatmapScale.Even)
    {
        if (value <= 0 || max <= 0) return 0;
        var share = value / (double)max;
        if (scale == HeatmapScale.Root) share = Math.Sqrt(share);
        // The hair off keeps a value that sits exactly on a step's edge in that step.
        return Math.Clamp((int)Math.Ceiling(share * 5 - 1e-9), 1, 5);
    }

    /// <summary>What each of the six steps holds across these blocks, for the legend: hovering one lights its days and says this.</summary>
    public static HeatmapStep[] Steps(IEnumerable<HeatmapBlock> blocks, long max, HeatmapScale scale = HeatmapScale.Even)
    {
        var days = new int[6];
        foreach (var block in blocks)
            foreach (var cell in block.Cells)
                if (cell.Known) days[Level(cell.Total, max, scale)]++;
        long Edge(int step)
        {
            var share = step / 5d;
            return (long)Math.Round(max * (scale == HeatmapScale.Root ? share * share : share));
        }
        return [.. Enumerable.Range(0, 6).Select(n => new HeatmapStep(n, days[n], n == 0 ? 0 : Edge(n - 1), Edge(n)))];
    }
}
