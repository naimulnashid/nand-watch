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

    /// <summary>One point a day for <c>TrendChart</c>, unknown days null.</summary>
    public static List<DayPoint> Points(IEnumerable<DayWrites> days) =>
        [.. days.Select(d => new DayPoint(Heatmap.Iso(d.Date), Bytes(d)))];

    /// <summary>The recorded days for <see cref="Heatmap.Expanded"/>; unknown days are left out.</summary>
    public static List<(string Date, long Total)> Recorded(IEnumerable<DayWrites> days) =>
        [.. days.Where(d => d.State != DayState.Unknown).Select(d => (Heatmap.Iso(d.Date), (d.Units ?? 0) * HealthLog.BytesPerDataUnit))];
}
