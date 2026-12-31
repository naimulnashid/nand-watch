using NandWatch.Core.Apps;
using NandWatch.Core.Naming;
using NandWatch.Core.Query;

namespace NandWatch.App.Views;

/// <summary>
/// Stand-in data for the loading skeletons: the shape of a real page, no
/// database. Invented values; they are drawn as grey bars, never as figures.
/// </summary>
public static class Placeholder
{
    public static IReadOnlyList<DriveSummary> Drives(DateTimeOffset now)
    {
        DriveSummary One(long id, string model, string letter, bool health) => new(
            new DriveRow(id, model, "0000_0000_0000_0000.", "FW1.0", now, null, 150, null),
            new LatestReading(now, 40, 85, 0, health, 0, 100, 5, 20, 10_000, 1_000, 40, 0, 0, 0),
            health ? new LifeEstimate { WrittenTb = 48m, RatedTbw = 150, UsedByWritesPercent = 32m, VendorPercentUsed = 20 } : null,
            [new VolumeRow(letter, 500_000_000_000, 100_000_000_000, now)],
            null, null, 0);
        return [One(1, "Example drive", "C:", true), One(2, "Example drive", "D:", false)];
    }

    public static DriveDetail Drive(DateTimeOffset now)
    {
        var summary = Drives(now)[0];
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var days = Enumerable.Range(0, 30).Select(i => new DayWrites(today.AddDays(i - 29), 100_000 + i % 5 * 20_000, DayState.Known, false)).ToList();
        var hours = Enumerable.Range(0, 7 * 24).Select(i => new TimePoint(now.AddHours(i - 7 * 24), 40 + i % 6)).ToList();
        var space = Enumerable.Range(0, 90).Select(i => new TimePoint(now.AddDays(i - 90), 100e9)).ToList();
        return new DriveDetail(summary,
            Enumerable.Range(0, 30).Select(i => new TimePoint(now.AddDays(i - 30), 40 + i * 0.1)).ToList(),
            days, days, hours, [new VolumeSeries("C:", 500_000_000_000, space)], days, days);
    }

    private static AppBook Book()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var apps = Enumerable.Range(0, 25).Select(i => new AppInfo($"{i}", $"Example app {i}", $"Example app {i}", false, null)).ToDictionary(a => a.Key);
        return new AppBook(apps, [.. apps.Keys.SelectMany((key, i) => Enumerable.Range(0, 30).Select(day =>
            new AppDay(key, key, $"Example app {i}", "svc:example", 1 + day % 2, today.AddDays(day - 29).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), (26 - i) * 100_000_000L, (26 - i) * 200_000_000L)))]);
    }

    public static AppsData Apps() => new([(null, "All drives"), (1, "C: Example drive")], Book(),
        DateOnly.FromDateTime(DateTime.Now).AddDays(-29), new Dictionary<string, string>(), new Dictionary<string, AppIcon>(), true);

    public static AppPageData App() => new(Book(), "3", [(1, "C: Example drive"), (2, "D: Example drive")], new Dictionary<string, string>(), new Dictionary<string, AppIcon>());

    public static SyncData Sync(DateTimeOffset now) => new(
        new HistorySummary(1000, 500, now.AddDays(-30), now, now),
        Enumerable.Range(0, 25).Select(i => new RunRow(i, now.AddHours(-i), "scheduled", "ok", 2, null, 100, null)).ToList(),
        [],
        @"D:\Example\nand-watch",
        RunTotal: 500);
}
