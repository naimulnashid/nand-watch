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
    /// The heat map's scale: the most written in one day. A day that carries
    /// whole unrecorded days takes the top step but sets no scale, or it would
    /// put every ordinary day on the first step for good.
    /// </summary>
    public static long Peak(IReadOnlyList<DayWrites> days)
    {
        var single = days.Where(d => !d.SpansDays).Select(d => d.Units ?? 0).DefaultIfEmpty(0).Max();
        return (single > 0 ? single : days.Max(d => d.Units ?? 0)) * HealthLog.BytesPerDataUnit;
    }

    /// <summary>The recorded days for <see cref="Heatmap.Expanded"/>; unknown days are left out.</summary>
    public static List<(string Date, long Total)> Recorded(IEnumerable<DayWrites> days) =>
        [.. days.Where(d => d.State != DayState.Unknown).Select(d => (Heatmap.Iso(d.Date), (d.Units ?? 0) * HealthLog.BytesPerDataUnit))];
}
