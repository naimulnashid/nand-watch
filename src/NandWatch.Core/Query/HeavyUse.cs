using NandWatch.Core.Nvme;
using NandWatch.Core.View;

namespace NandWatch.Core.Query;

/// <summary>
/// A day on which a drive wrote or read far more than it usually does: the
/// alert for a program gone wrong, or a copy nobody expected.
/// </summary>
/// <remarks>
/// <para><b>Against the drive's own usual day, not a fixed amount</b>: the
/// median of its recorded days in <see cref="Window"/>, so one heavy day does
/// not raise the bar for the next. Days off, days with no record and totals of
/// several days are left out of it, and a total of several days is never a
/// heavy day itself.</para>
/// <para><b>The factors were chosen on the owner's history</b> (2026-12-31, the
/// hourly-read drive, about six weeks): writes past 2.5 times marked one day,
/// reads past 5 times marked two. Reads swing far more from day to day and do
/// not wear the drive; at 2.5 times they would have marked a day a week.</para>
/// <para><b>Raised once a day for each</b>: on the reading that takes the day's
/// total past the line, which does not move during the day.</para>
/// </remarks>
public static class HeavyUse
{
    public const double WriteFactor = 2.5, ReadFactor = 5;

    /// <summary>Below this a day is not worth a notification, however quiet the drive usually is.</summary>
    public const double FloorBytes = 100e9;

    /// <summary>How far back the usual day looks.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(60);

    /// <summary>Recorded days needed before there is a usual day.</summary>
    public const int MinDays = 14;

    /// <param name="points">The counter's readings since <see cref="Window"/> ago, the new one last.</param>
    /// <param name="interval">The drive's expected gap between readings (<see cref="HealthQueries.HealthInterval"/>).</param>
    public static Alert? Check(string drive, IReadOnlyList<CounterPoint> points, bool reads, TimeSpan interval)
    {
        if (points.Count < 2) return null;
        var day = points[^1].LocalDate;
        var days = WriteHistory.Daily(points, points[0].LocalDate, day, interval).Days;
        var today = days[^1];
        if (today.SpansDays) return null;

        var usual = days.SkipLast(1).Where(d => d.State == DayState.Known && !d.SpansDays)
            .Select(d => DailyBytes.Bytes(d) ?? 0).Order().ToList();
        if (usual.Count < MinDays) return null;
        var median = (usual[(usual.Count - 1) / 2] + usual[usual.Count / 2]) / 2;

        var total = DailyBytes.Bytes(today) ?? 0;
        var grew = Math.Max(0, points[^1].Value - points[^2].Value) * (double)HealthLog.BytesPerDataUnit;
        var line = Math.Max(FloorBytes, median * (reads ? ReadFactor : WriteFactor));
        if (total < line || total - grew >= line) return null;

        var when = interval > WriteHistory.ShortInterval ? $"in the day to {Format.DayShort(day)}" : "today";
        return new Alert(reads ? "heavy-reads" : "heavy-writes", AlertLevel.Warning,
            $"{drive}: {Format.BytesText(total)} {(reads ? "read" : "written")} {when}",
            $"Its usual day is {Format.BytesText(median)}. If you did not expect it, Task Manager's Disk column shows what is using the drive now.");
    }
}
