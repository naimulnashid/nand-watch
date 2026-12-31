using NandWatch.Core.Nvme;
using NandWatch.Core.Query;

namespace NandWatch.Core.View;

/// <summary>
/// A drive's days as Onyx's charts take them. A day the drive was off is a
/// recorded zero; a day it ran with nothing collecting is no record at all,
/// so the trend chart says "Not recorded" and the heat map draws "no data".
/// </summary>
public static class DailyBytes
{
    public static double? Bytes(DayWrites day) =>
        day.State == DayState.Unknown ? null : (day.Units ?? 0) * (double)HealthLog.BytesPerDataUnit;

    /// <summary>One point a day for <c>TrendChart</c>: unknown days null, and a total of several days said to be one.</summary>
    public static List<DayPoint> Points(IEnumerable<DayWrites> days) =>
        [.. days.Select(d => new DayPoint(Heatmap.Iso(d.Date), Bytes(d), d.DaysCovered))];

    /// <summary>
    /// The heat map's scale: the most written in one day. A total of several
    /// days sets no scale, or it would put every ordinary day on the first step.
    /// </summary>
    public static long Peak(IReadOnlyList<DayWrites> days)
    {
        return days.Where(d => !d.SpansDays).Select(d => d.Units ?? 0).DefaultIfEmpty(0).Max() * HealthLog.BytesPerDataUnit;
    }

    /// <summary>The days with a figure of their own for <see cref="Heatmap.Expanded"/>: unknown days and totals of several days are left out.</summary>
    public static List<(string Date, long Total)> Recorded(IEnumerable<DayWrites> days) =>
        [.. days.Where(d => d.State != DayState.Unknown && !d.SpansDays).Select(d => (Heatmap.Iso(d.Date), (d.Units ?? 0) * HealthLog.BytesPerDataUnit))];

    /// <summary>
    /// The whole history as heat maps of 26 weeks, oldest first, the last ending
    /// today: each is full width, and the weeks before the first day are "no data"
    /// at its left. <see cref="Heatmap.Expanded"/> starts at the first day instead,
    /// which left a ten-week history a third of a card (the owner, 2026-12-31).
    /// </summary>
    public static List<HeatmapBlock> Blocks(IReadOnlyList<(string Date, long Total)> daily, DateOnly today)
    {
        var from = daily.Count == 0 ? Heatmap.Iso(today) : daily.Min(d => d.Date)!;
        var blocks = new List<HeatmapBlock> { Heatmap.Recent(daily, today) };
        while (string.CompareOrdinal(blocks[0].First, from) > 0)
            blocks.Insert(0, Heatmap.Recent(daily, Heatmap.Parse(blocks[0].First).AddDays(-1)));
        return blocks;
    }

    /// <summary>"3.39 TB over 51 days": a total of several days, said to be one.</summary>
    public static string OverDays(DayWrites day) => $"{Format.BytesText(Bytes(day) ?? 0)} over {day.DaysCovered} days";

    /// <summary>
    /// A drive's newest daily writes in one line, for the tray's tooltip: today's
    /// beside yesterday's, or, for a drive read once a day, the day up to its
    /// last read. Null before any reading of its writes.
    /// </summary>
    public static string? Newest(IReadOnlyList<DayWrites> days, DateOnly today, bool readDaily)
    {
        if (days.LastOrDefault(d => d.State == DayState.Known) is not { } last) return null;
        if (last.SpansDays) return $"{Format.BytesText(Bytes(last) ?? 0)} written over {last.DaysCovered} days";
        var written = $"{Format.BytesText(Bytes(last) ?? 0)} written";
        if (readDaily) return $"{written} in the day to {Format.DayShort(last.Date)}";
        if (last.Date != today) return $"{written} on {Format.DayShort(last.Date)}";
        var before = days.FirstOrDefault(d => d.Date == today.AddDays(-1));
        return before is { SpansDays: false } && Bytes(before) is { } bytes
            ? $"{written} today, {Format.BytesText(bytes)} yesterday"
            : $"{written} today";
    }
}
