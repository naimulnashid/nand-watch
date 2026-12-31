using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NandWatch.App.Controls;
using NandWatch.App.Theme;
using NandWatch.Core.Query;
using NandWatch.Core.View;
using Projection = NandWatch.Core.Query.Projection;

namespace NandWatch.App.Views;

/// <summary>The figure cards the Overview and a drive's own page both show, so the two never say a thing differently.</summary>
public static class DriveCards
{
    /// <summary>The percentage of its life from which a drive counts as wearing, on either figure.</summary>
    public const int Worn = 80;

    /// <summary>The share of a volume below which its free space is short.</summary>
    public const double Low = 0.1;

    /// <summary>What is wrong with a drive, in words, over everything else it has; null when nothing broke.</summary>
    public static Border? Trouble(LatestReading? l)
    {
        if (l is not { HasHealth: true }) return null;
        var found = new List<string>();
        if (l.CriticalWarning is > 0 and var bits) found.Add($"It reports: {Alerts.Describe((Core.Nvme.CriticalWarning)bits)}.");
        if (l.AvailableSpare <= l.SpareThreshold) found.Add($"Its spare blocks are at {l.AvailableSpare}%, and it warns at {l.SpareThreshold}%.");
        if (l.MediaErrors > 0) found.Add($"It could not read back data {Format.Count(l.MediaErrors.Value)} {(l.MediaErrors == 1 ? "time" : "times")}.");
        return found.Count == 0 ? null : Parts.Alert("Back up what matters on this drive now", string.Join(" ", found));
    }

    /// <summary>The figures that matter only when they change: below the charts, since <see cref="Trouble"/> brings a bad one to the top.</summary>
    public static IReadOnlyList<Border> Condition(LatestReading latest, int delay) =>
    [
        Parts.FigureCard(LineIcon.Layers, "Spare blocks",
            Parts.NumberValue(latest.AvailableSpare ?? 0, v => Math.Round(v).ToString("N0"), "%", latest.AvailableSpare <= latest.SpareThreshold ? OnyxTheme.DangerBrush : null),
            $"The drive warns at {latest.SpareThreshold}%", delay),
        Parts.FigureCard(LineIcon.Clock, "Power-on time", Parts.CountValue(latest.PowerOnHours ?? 0, "h"),
            latest.PowerCycles is { } cycles ? $"Over {Format.Count(cycles)} power cycles" : null, delay + 40),
        Parts.FigureCard(LineIcon.ZapOff, "Unsafe shutdowns", Parts.CountValue(latest.UnsafeShutdowns ?? 0),
            null, delay + 80, "Times the drive lost power without being told first, over its whole life."),
        Parts.FigureCard(LineIcon.TriangleAlert, "Media errors", Parts.CountValue(latest.MediaErrors ?? 0, null, latest.MediaErrors > 0 ? OnyxTheme.DangerBrush : null),
            null, delay + 120, "Data the drive could not read back, over its whole life."),
    ];

    public static Border ErrorLog((DateTimeOffset Since, long Value)? log, DateTimeOffset now, int delay) =>
        Parts.FigureCard(LineIcon.ScrollText, "Error log",
            log is { Value: > 0 } l ? Parts.CountValue(l.Value) : Parts.TextValue("Empty"),
            log is { Value: > 0 } l2 ? $"The newest entry's number, unchanged since {Format.When(l2.Since, now, TimeZoneInfo.Local)}" : null,
            delay, "Rejected requests from software add to it; it is not wear.");

    /// <summary>Why a drive has no writes or wear, and what would bring them.</summary>
    public static string NoHealth(RefusalRow? refused, bool rstInstalled) => refused is null
        ? "No health log has been read from this drive yet. Temperature, free space and its error log are recorded every hour."
        : rstInstalled
            ? "Intel RST does not pass this drive's health log on to a standard account. The RST reader is installed and reads it once a day; its first read has not landed yet (Sync now fetches it). Temperature, free space and the error log are recorded every hour."
            : "Intel RST does not pass this drive's health log on to a standard account, so its wear, data written and spare are not recorded yet. Temperature, free space and the error log are recorded every hour. scripts\\Install.ps1 -RstReader adds a daily read through Intel RST (one administrator approval).";

    public static Border Life(LifeEstimate life, int delay)
    {
        var used = life.UsedByWritesPercent;
        return Parts.FigureCard(LineIcon.Gauge, "Life used by writes",
            used is { } u ? Parts.NumberValue((double)u, v => v.ToString("N1"), "%", u >= Worn ? OnyxTheme.WarningBrush : OnyxTheme.AccentBrightBrush) : Parts.TextValue("–"),
            used is null ? $"{Format.BytesText((double)life.WrittenTb * 1e12)} written; no endurance rating is known for this model"
                         : $"{Format.BytesText((double)life.WrittenTb * 1e12)} of {Format.Tbw(life.RatedTbw!.Value)} written", delay,
            "Bytes written against the maker's endurance rating. Terabytes are decimal (10^12 bytes), as ratings are; HWiNFO and similar tools show binary ones, about 10% lower for the same bytes.",
            used is { } share ? WearBar((double)share, delay) : null);
    }

    public static Border Estimate(LatestReading latest, int delay) =>
        Parts.FigureCard(LineIcon.HeartPulse, "Drive's own estimate",
            Parts.NumberValue(latest.PercentageUsed ?? 0, v => Math.Round(v).ToString("N0"), "% used", latest.PercentageUsed >= Worn ? OnyxTheme.WarningBrush : null),
            null, delay, "The drive's own Percentage Used, worked out by its maker. It moves in whole steps and can pass 100%.",
            latest.PercentageUsed is { } own ? WearBar(own, delay) : null);

    public static Border Pace(LifeEstimate life, int historyDays, int delay) =>
        Parts.FigureCard(LineIcon.TrendingUp, "Pace",
            life.Rate30 is { } rate ? Parts.NumberValue((double)(rate.TbPerDay * 1000), v => v.ToString("N1"), "GB/day") : Parts.TextValue("Not yet"),
            PaceLine(life, historyDays), delay,
            "When the 30-day and the 90-day pace meet the rating; the Life chart has the dates. The rating is the warranty's limit, not a failure date.");

    private static string PaceLine(LifeEstimate life, int historyDays)
    {
        if (life.Rate30 is null) return $"Needs {Projection.MinimumHistory.TotalDays:0} days of history; {(historyDays < 1 ? "under a day" : historyDays == 1 ? "1 day" : $"{historyDays} days")} so far";
        var span = $"Over the last {life.Rate30.SpanDays:0} days";
        if (life.End30 is null) return life.RatedTbw is null ? span : $"{span}; at this pace the rating is more than a century away";
        // The years: an estimate from two paces is no better than that, and the drive's page has the dates.
        var (from, to) = (life.End30.Value.Year, (life.End90 ?? life.End30.Value).Year);
        return $"{span}\nRating met {(from == to ? from : $"{Math.Min(from, to)} to {Math.Max(from, to)}")}";
    }

    public static Border Temperature(LatestReading? latest, int delay)
    {
        var hot = latest?.SensorTemperatureC is { } t && latest.WarningTemperatureC is { } w && t >= w;
        return Parts.FigureCard(LineIcon.Thermometer, "Temperature",
            latest?.SensorTemperatureC is { } c ? Parts.NumberValue(c, v => Math.Round(v).ToString("N0"), "°C", hot ? OnyxTheme.WarningBrush : null) : Parts.TextValue("–"),
            latest?.WarningTemperatureC is { } warn ? $"The drive warns at {warn}°C" : latest?.SensorTemperatureC is null ? "Not reported by the drive" : null, delay,
            bar: latest is { SensorTemperatureC: { } now, WarningTemperatureC: { } limit and > 0 } ? Bar((double)now / limit, hot, delay) : null);
    }

    /// <summary>All of a drive's volumes together; amber when any one of them is short.</summary>
    public static Border FreeSpace(IReadOnlyList<VolumeRow> volumes, int delay)
    {
        var free = volumes.Sum(v => (double)v.FreeBytes);
        var total = volumes.Sum(v => (double)v.TotalBytes);
        var low = volumes.Any(v => v.TotalBytes > 0 && (double)v.FreeBytes / v.TotalBytes < Low);
        return Parts.FigureCard(LineIcon.MemoryStick, "Free space",
            total > 0 ? Parts.NumberValue(free / total * 100, v => v.ToString("N1"), "%", low ? OnyxTheme.WarningBrush : null) : Parts.TextValue("–"),
            total > 0 ? $"{Format.BytesText(free)} of {Format.BytesText(total)}" : "No volume on this drive", delay);
    }

    /// <summary>How far through its life a figure says the drive is: amber from where the status says so too.</summary>
    private static Grid WearBar(double percent, int delay) => Bar(percent / 100, percent >= Worn, delay);

    private static Grid Bar(double fraction, bool warn, int delay) =>
        Ui.ShareBar(fraction, warn ? OnyxTheme.WarningBrush : OnyxTheme.AccentBrush, delayMs: delay);
}
