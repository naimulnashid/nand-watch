using System.Globalization;
using Microsoft.Data.Sqlite;
using NandWatch.AppTracer;
using NandWatch.Core.Data;
using NandWatch.Core.Naming;
using NandWatch.Core.Nvme;
using NandWatch.Core.Query;

namespace NandWatch.Core.Apps;

/// <summary>What one app wrote and read over a range.</summary>
/// <param name="Path">One of its program files, for its icon; null when it has none.</param>
/// <param name="BaseName">What it is called when the owner has not renamed it; its logo and brand colour go by this.</param>
public sealed record AppUse(string Key, string Name, long Written, long Read, int Days, string? Path, string? BaseName = null, bool Hidden = false);

/// <summary>An app as the owner has it: its own name for it, or the app's; its colour; whether it is left out of the list.</summary>
public sealed record AppInfo(string Key, string Name, string BaseName, bool Hidden, string? Color);

/// <summary>What one program did on one drive in a day.</summary>
/// <param name="Key">The app it is counted under, merges included; <paramref name="OwnKey"/> is the one its name gives.</param>
/// <param name="Program">What that program is called, when its app has several.</param>
public sealed record AppDay(string Key, string OwnKey, string Program, string Identity, long DriveId, string Date, long Written, long Read);

/// <summary>Apps over a range, read once: the lists, the charts and an app's own page are sums of the same rows.</summary>
public sealed record AppBook(IReadOnlyDictionary<string, AppInfo> Apps, IReadOnlyList<AppDay> Rows)
{
    public AppBook Where(Func<AppDay, bool> keep) => this with { Rows = [.. Rows.Where(keep)] };

    /// <summary>Every app with any bytes, most first.</summary>
    public IReadOnlyList<AppUse> Uses() => [.. Rows.GroupBy(r => r.Key).Select(g =>
    {
        var app = Apps[g.Key];
        // The icon is a program's that ran lately and did most, so it is likely still there: the app's own before one merged into it.
        var path = g.OrderByDescending(r => r.OwnKey == r.Key).ThenByDescending(r => r.Date, StringComparer.Ordinal).ThenByDescending(r => r.Written + r.Read)
            .Select(r => AppIdentity.PathOf(r.Identity)).FirstOrDefault(p => p is not null);
        return new AppUse(g.Key, app.Name, g.Sum(r => r.Written), g.Sum(r => r.Read), g.Select(r => r.Date).Distinct().Count(), path, app.BaseName, app.Hidden);
    }).Where(a => a.Written + a.Read > 0).OrderByDescending(a => a.Written + a.Read)];

    /// <summary>
    /// Each app's colour as a hex, by its shown name: the owner's, else its brand's,
    /// else one by rank. Asked of the whole history, so an app keeps its own in any range.
    /// </summary>
    public IReadOnlyDictionary<string, string> Colors()
    {
        var ranked = Rows.GroupBy(r => r.Key).OrderByDescending(g => g.Sum(r => r.Written + r.Read)).Select(g => Apps[g.Key]).ToList();
        var byBase = AppColors.Assign(ranked.Select(a => a.BaseName));
        var map = new Dictionary<string, string>();
        foreach (var app in ranked) map[app.Name] = app.Color ?? byBase[app.BaseName];
        return map;
    }

    /// <summary>
    /// A day of the tracer's for each day from its first: one on which the app
    /// did nothing is a zero, one the tracer has no record of is none.
    /// </summary>
    public IReadOnlyList<View.DayPoint> Daily(string key, Func<AppDay, long> of, DateOnly to)
    {
        var recorded = Rows.Select(r => r.Date).ToHashSet();
        if (recorded.Count == 0) return [];
        var byDate = Rows.Where(r => r.Key == key).GroupBy(r => r.Date).ToDictionary(g => g.Key, g => g.Sum(of));
        var points = new List<View.DayPoint>();
        for (var d = DateOnly.ParseExact(recorded.Min(StringComparer.Ordinal)!, "yyyy-MM-dd", CultureInfo.InvariantCulture); d <= to; d = d.AddDays(1))
        {
            var date = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            points.Add(new View.DayPoint(date, recorded.Contains(date) ? byDate.GetValueOrDefault(date) : null));
        }
        return points;
    }
}

/// <summary>Which programs wrote to and read from each drive, by day: the app tracer's files, kept in the history.</summary>
public static class AppHistory
{
    /// <summary>When the newest day file taken in was saved.</summary>
    public const string SavedKey = "apps_saved_utc";

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// Takes in every day saved since the last time. A day file holds the
    /// whole day so far, so a day is replaced, never added to; and never made
    /// smaller, which would mean the tracer lost its file and began the day again.
    /// </summary>
    /// <param name="look">How a program's file spells its name; the real one reads the file.</param>
    /// <returns>Days taken in.</returns>
    public static int TakeIn(SqliteConnection conn, string folder, Func<string, string?>? look = null)
    {
        if (!Directory.Exists(folder)) return 0;
        look ??= path => Spellings.Look(path)?.Product;
        var known = HealthDb.GetMeta(conn, SavedKey) is { Length: > 0 } t ? HealthDb.ParseIso(t) : DateTimeOffset.MinValue;
        var newest = known;
        var taken = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "????-??-??.json").Order(StringComparer.Ordinal))
        {
            if (DayFile.Read(file) is not { } day || HealthDb.ParseIso(HealthDb.Iso(day.Saved)) <= known) continue;
            foreach (var disk in day.Disks) Keep(conn, day.Date, disk, look);
            if (day.Saved > newest) newest = day.Saved;
            taken++;
        }
        if (taken > 0) HealthDb.SetMeta(conn, SavedKey, HealthDb.Iso(newest));
        return taken;
    }

    private static void Keep(SqliteConnection conn, DateOnly date, DiskDay disk, Func<string, string?> look)
    {
        byte[] descriptor;
        try { descriptor = Convert.FromBase64String(disk.Descriptor); }
        catch (FormatException) { return; }
        // Only the drives this app keeps: a USB stick's programs have nowhere to be shown.
        if (DeviceDescriptor.Parse(descriptor) is not { } device || HealthQueries.DriveId(conn, device.Product, device.Serial) is not { } driveId) return;
        foreach (var row in disk.Rows) Keep(conn, driveId, date, row, look);
    }

    public static void Keep(SqliteConnection conn, long driveId, DateOnly date, Row row, Func<string, string?> look)
    {
        var id = HealthDb.Scalar<long?>(conn, "SELECT id FROM apps WHERE identity = $i;", ("$i", row.Program))
            ?? HealthDb.Scalar<long>(conn, "INSERT INTO apps (identity, product) VALUES ($i, $p) RETURNING id;",
                ("$i", row.Program), ("$p", AppIdentity.PathOf(row.Program) is { } path ? look(path) : null));
        HealthDb.Exec(conn, """
            INSERT INTO app_days (drive_id, local_date, app_id, written, read) VALUES ($d, $l, $a, $w, $r)
            ON CONFLICT (drive_id, local_date, app_id) DO UPDATE SET written = MAX(written, excluded.written), read = MAX(read, excluded.read);
            """, ("$d", driveId), ("$l", Day(date)), ("$a", id), ("$w", row.Written), ("$r", row.Read));
    }

    /// <summary>The first day any app was recorded; null when none was, or before a version-4 collector opened the history.</summary>
    public static DateOnly? First(SqliteConnection conn) =>
        HealthQueries.HasTable(conn, "app_days") && HealthDb.Scalar<string?>(conn, "SELECT MIN(local_date) FROM app_days;") is { } d
            ? DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    /// <summary>The drives that have apps recorded.</summary>
    public static HashSet<long> Drives(SqliteConnection conn)
    {
        var ids = new HashSet<long>();
        if (!HealthQueries.HasTable(conn, "app_days")) return ids;
        using var cmd = HealthDb.Command(conn, "SELECT DISTINCT drive_id FROM app_days;");
        using var r = cmd.ExecuteReader();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    /// <summary>Every app over a range of days, most bytes first.</summary>
    /// <param name="driveId">One drive, or null for all of them together.</param>
    public static IReadOnlyList<AppUse> Over(SqliteConnection conn, long? driveId, DateOnly from, DateOnly to) => Read(conn, driveId, from, to).Uses();

    /// <summary>The rows of a range, named and merged as the owner has them; the whole history when no range is given.</summary>
    public static AppBook Read(SqliteConnection conn, long? driveId = null, DateOnly? from = null, DateOnly? to = null)
    {
        if (!HealthQueries.HasTable(conn, "app_days")) return new AppBook(new Dictionary<string, AppInfo>(), []);
        var settings = AppSettings.Read(conn);
        var programs = new Dictionary<long, (ResolvedApp App, string Identity)>();
        var names = new Dictionary<string, string>();
        using (var cmd = HealthDb.Command(conn, "SELECT id, identity, product FROM apps ORDER BY id;"))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                var app = AppIdentity.Resolve(r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2));
                programs[r.GetInt64(0)] = (app, r.GetString(1));
                names.TryAdd(app.GroupKey, app.DisplayName);
            }

        var apps = names.ToDictionary(n => n.Key, n =>
        {
            var own = settings.GetValueOrDefault(n.Key);
            return new AppInfo(n.Key, own?.Name ?? n.Value, n.Value, own?.Hidden ?? false, own?.Color);
        });
        // One merged into an app this history has never seen stays on its own.
        string Into(string key) => settings.GetValueOrDefault(key)?.MergedInto is { } into && apps.ContainsKey(into) ? into : key;

        var rows = new List<AppDay>();
        using (var cmd = HealthDb.Command(conn, """
            SELECT app_id, drive_id, local_date, written, read FROM app_days
            WHERE ($f IS NULL OR local_date >= $f) AND ($t IS NULL OR local_date <= $t) AND ($d IS NULL OR drive_id = $d);
            """, ("$f", from is { } f ? Day(f) : null), ("$t", to is { } t ? Day(t) : null), ("$d", driveId)))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                var (app, identity) = programs[r.GetInt64(0)];
                rows.Add(new AppDay(Into(app.GroupKey), app.GroupKey, app.MemberName, identity, r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4)));
            }
        return new AppBook(apps, rows);
    }
}
