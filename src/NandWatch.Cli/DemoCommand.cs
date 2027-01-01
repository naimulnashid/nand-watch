using System.Globalization;
using NandWatch.Core;
using NandWatch.Core.Apps;
using NandWatch.Core.Data;
using NandWatch.Core.Nvme;
using NandWatch.Core.Query;

namespace NandWatch.Cli;

/// <summary>
/// <c>nandwatch demo-data &lt;dir&gt;</c>: an invented history for screenshots
/// and for trying the app without touching the real one. Two healthy invented
/// drives and a third that is failing (its alerts come from the app's own rules),
/// read hourly while the "PC" is on, with days off, one stretch where nothing
/// collected, a hot spell, a free-space clean-up and a few failed runs, so
/// every state the pages draw appears. Seeded, so it is the same every time
/// for the same <c>NANDWATCH_DEMO_NOW</c>.
/// </summary>
internal static class DemoCommand
{
    private sealed class Drive(string model, string id, decimal ratedTbw, decimal writtenTb, decimal readTb, long poh, long cycles, long unsafeShutdowns,
        double meanGbPerDay, double baseTempC, short warningC, string letter, double totalBytes, double freeStart, double freeEnd, double vendorFactor, int disk, bool failing = false)
    {
        public DriveIdentity Identity { get; } = new(model, id, "DEMO1.0");
        public decimal RatedTbw { get; } = ratedTbw;
        public UInt128 Written = (UInt128)(writtenTb * 1_953_125);
        public UInt128 Read = (UInt128)(readTb * 1_953_125);
        public UInt128 ReadCommands, WriteCommands, BusyMinutes;
        public UInt128 PowerOnHours = (UInt128)poh, PowerCycles = (UInt128)cycles, UnsafeShutdowns = (UInt128)unsafeShutdowns;
        public uint WarningMinutes;
        public double MeanGbPerDay { get; } = meanGbPerDay;
        public double BaseTempC { get; } = baseTempC;
        public short WarningC { get; } = warningC;
        public string Letter { get; } = letter;
        public double TotalBytes { get; } = totalBytes;
        public double FreeStart { get; } = freeStart;
        public double FreeEnd { get; } = freeEnd;

        /// <summary>The drive's own wear estimate trails bytes written, as the real Micron's does (21% against 32.6%).</summary>
        public byte PercentUsed => (byte)Math.Min(255, (int)(HealthLog.Terabytes(Written) / RatedTbw * 100 * (decimal)vendorFactor));
        public int Disk { get; } = disk;
        public bool Failing { get; } = failing;
        /// <summary>The last reading, as the collector would have it, for the alerts between two.</summary>
        public LatestReading? Last;
        public decimal LastUsed;
        public long Id;
    }

    /// <summary>The failing drive's spare blocks: used up over the last two months, past the 10% it warns at.</summary>
    private static byte Spare(int daysLeft) => (byte)Math.Clamp(6 + daysLeft / 7, 6, 15);

    private static int MediaErrors(int daysLeft) => daysLeft switch { > 45 => 0, > 24 => 1, > 6 => 3, _ => 4 };

    public static int Run(string[] args)
    {
        if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Usage: nandwatch demo-data <dir> [--days N] [--healthy]");
        var root = Path.GetFullPath(args[0]);
        var days = Program.Arg(args, "days") is { } n ? int.Parse(n, CultureInfo.InvariantCulture) : 180;
        var dataDir = Path.Combine(root, "data");
        var localDir = Path.Combine(root, "local");
        var dbPath = AppPaths.DatabasePath(dataDir);
        if (File.Exists(dbPath)) throw new InvalidOperationException($"{dbPath} exists already. Delete {root} first: an invented history must never be mixed into another.");

        var now = Environment.GetEnvironmentVariable("NANDWATCH_DEMO_NOW") is { Length: > 0 } pinned
            ? DateTimeOffset.Parse(pinned, CultureInfo.InvariantCulture) : DateTimeOffset.Now;
        var zone = TimeZoneInfo.Local;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var rng = new Random(2026);

        Drive[] drives =
        [
            new("Example QLC 512GB", "DEMO_0000_0000_0001.", 150, 34.0m, 38.0m, 11_800, 1_180, 44, 70, 37, 87, "C:", 510.8e9, 0.24, 0.17, 0.65, disk: 1),
            new("Example TLC 2TB", "DEMO_0000_0000_0002.", 1200, 28.0m, 32.0m, 3_200, 1_150, 28, 55, 45, 85, "D:", 2000.4e9, 0.12, 0.06, 0.5, disk: 0),
            new("Example Industrial Wide-Temperature MLC 960GB", "DEMO_0000_0000_0003.", 300, 262.0m, 191.0m, 31_400, 2_260, 173, 75, 41, 75, "E:", 960.2e9, 0.41, 0.33, 0.95, disk: 2, failing: true),
        ];
        // The README's pictures show an ordinary PC: no drive that is failing.
        if (Program.Flag(args, "healthy")) drives = [.. drives.Where(d => !d.Failing)];

        Directory.CreateDirectory(localDir);
        using var conn = HealthDb.Open(dbPath, allowSystemDrive: true);
        using (var tx = conn.BeginTransaction())
        {
            foreach (var d in drives)
            {
                d.Id = HealthDb.UpsertDrive(conn, d.Identity, now.AddDays(-days));
                HealthDb.SetDriveSettings(conn, d.Id, d.RatedTbw, null);
            }

            // Three days the PC ran but nothing collected; one hot afternoon; a clean-up of C:.
            var uncollected = (From: days - 120, To: days - 118);
            var hotDay = days - 30;
            var cleanupDay = days - 50;
            var unsafeDays = new HashSet<int> { days - 140, days - 75, days - 9 };

            // The apps start two months in, as they would for someone who installed the tracer later.
            for (var day = 0; day < days; day++)
            {
                var date = today.AddDays(day - days + 1);
                var isToday = date == today;
                if (!isToday && rng.NextDouble() < 0.08) continue;   // off all day: no readings, counters still

                var first = 8 + rng.Next(3);
                var last = 21 + rng.Next(3);
                // Today runs up to now, or a demo made late in the evening shows its collector as late.
                if (isToday)
                {
                    var hourNow = TimeZoneInfo.ConvertTime(now, zone).Hour;
                    (first, last) = (Math.Min(first, hourNow), Math.Max(last, hourNow));
                }
                var hours = Enumerable.Range(first, last - first + 1).ToList();
                var targets = drives.Select(d => d.MeanGbPerDay * Math.Exp(0.45 * Gaussian(rng)) * (rng.NextDouble() < 0.05 ? 4 : 1)).ToArray();
                var before = drives.Select(d => (d.Written, d.Read)).ToArray();
                foreach (var d in drives) d.PowerCycles++;
                if (unsafeDays.Contains(day)) foreach (var d in drives) d.UnsafeShutdowns++;

                foreach (var hour in hours)
                {
                    var local = date.ToDateTime(new TimeOnly(hour, 7));
                    var at = new DateTimeOffset(local, zone.GetUtcOffset(local));
                    if (at > now) break;

                    for (var i = 0; i < drives.Length; i++)
                    {
                        var d = drives[i];
                        var gb = targets[i] / hours.Count * (0.4 + 1.2 * rng.NextDouble());
                        var units = (UInt128)(gb * 1e9 / HealthLog.BytesPerDataUnit);
                        var readUnits = (UInt128)((double)units * (0.9 + 0.6 * rng.NextDouble()));
                        d.Written += units;
                        d.Read += readUnits;
                        d.WriteCommands += units * 512_000 / 32_768;
                        d.ReadCommands += readUnits * 512_000 / 16_384;
                        d.BusyMinutes += (UInt128)rng.Next(1, 5);
                        d.PowerOnHours++;
                    }

                    if (day >= uncollected.From && day <= uncollected.To) continue;
                    var trigger = hour == first ? "logon" : "hourly";
                    var run = HealthDb.StartRun(conn, trigger, at);
                    if (rng.NextDouble() < 0.004)
                    {
                        HealthDb.FinishRun(conn, run, "failed", 0, null, 40, "Invented failure: the drive did not answer.", at.AddMilliseconds(40));
                        continue;
                    }

                    var daylight = Math.Sin((hour - 8) / 14.0 * Math.PI);
                    foreach (var d in drives)
                    {
                        var hot = day == hotDay && d.Letter == "D:" && hour is 15 or 16;
                        var temp = (short)Math.Round(hot ? d.WarningC + 1 : d.BaseTempC + 7 * daylight + 2 * Gaussian(rng));
                        if (hot) d.WarningMinutes += 6;
                        var spare = d.Failing ? Spare(days - 1 - day) : (byte)100;
                        var threshold = (byte)(d.Failing ? 10 : 5);
                        var health = new HealthLog
                        {
                            CriticalWarning = spare <= threshold ? CriticalWarning.SpareBelowThreshold : CriticalWarning.None,
                            CompositeTemperatureK = (ushort)(temp + 273),
                            AvailableSpare = spare,
                            AvailableSpareThreshold = threshold,
                            PercentageUsed = d.PercentUsed,
                            EnduranceGroupCriticalWarning = 0,
                            DataUnitsRead = d.Read,
                            DataUnitsWritten = d.Written,
                            HostReadCommands = d.ReadCommands,
                            HostWriteCommands = d.WriteCommands,
                            ControllerBusyMinutes = d.BusyMinutes,
                            PowerCycles = d.PowerCycles,
                            PowerOnHours = d.PowerOnHours,
                            UnsafeShutdowns = d.UnsafeShutdowns,
                            MediaErrors = (UInt128)(d.Failing ? MediaErrors(days - 1 - day) : 0),
                            ErrorLogEntries = 0,
                            WarningTemperatureMinutes = d.WarningMinutes,
                            CriticalTemperatureMinutes = 0,
                            TemperatureSensorsK = [(ushort)(temp + 273), 0, 0, 0, 0, 0, 0, 0],
                            ThermalLimit1Transitions = 0,
                            ThermalLimit2Transitions = 0,
                            ThermalLimit1Seconds = 0,
                            ThermalLimit2Seconds = 0,
                        };
                        HealthDb.InsertReading(conn, run, d.Id, new DriveReading
                        {
                            Drive = d.Identity,
                            DiskNumber = d.Disk,
                            At = at,
                            Health = health,
                            HealthPage = health.ToPage(),
                            SensorTemperatureC = temp,
                            WarningTemperatureC = d.WarningC,
                        }, zone);
                        var reading = new LatestReading(at, temp, d.WarningC, null, true, (int)health.CriticalWarning, spare, threshold, health.PercentageUsed,
                            (long)d.PowerOnHours, (long)d.PowerCycles, (long)d.UnsafeShutdowns, (long)health.MediaErrors, d.WarningMinutes, 0, at);
                        var used = HealthLog.Terabytes(d.Written) / d.RatedTbw * 100;
                        foreach (var alert in Alerts.Compare(d.Identity.Model, d.Last, reading, d.LastUsed, used)) HealthDb.InsertAlert(conn, d.Id, alert, at);
                        (d.Last, d.LastUsed) = (reading, used);

                        var progress = (double)day / days;
                        var free = d.FreeStart + (d.FreeEnd - d.FreeStart) * progress + (d.Letter == "C:" && day >= cleanupDay ? 0.06 : 0) + 0.003 * Gaussian(rng);
                        HealthDb.InsertVolume(conn, run, d.Id, new VolumeReading(d.Letter, d.Disk, (long)d.TotalBytes, (long)(d.TotalBytes * free)), at, zone);
                    }
                    HealthDb.FinishRun(conn, run, "ok", drives.Length, hour == first ? "ok" : null, 30 + rng.Next(40), null, at.AddMilliseconds(60));
                }
                if (day < days - 60) continue;
                for (var i = 0; i < drives.Length; i++)
                    InventApps(conn, drives[i], date, (double)(drives[i].Written - before[i].Written) * 512_000, (double)(drives[i].Read - before[i].Read) * 512_000, rng);
            }
            // Windows' side of the story (the Events page): its record of the
            // unsafe shutdowns above, missing one (power cut while asleep), and a
            // handful of storage events: on the failing drive, and on a disk that is no longer attached.
            long record = 1;
            DateTimeOffset At(int day, int hour)
            {
                var local = today.AddDays(day - days + 1).ToDateTime(new TimeOnly(hour, 9));
                return new DateTimeOffset(local, zone.GetUtcOffset(local));
            }
            foreach (var day in unsafeDays.Where(d => d != days - 75))
            {
                HealthDb.InsertEvent(conn, new SystemEvent(At(day, 9), Core.View.SystemEvents.KernelPower, 41, 1, null, record++), zone);
                HealthDb.InsertEvent(conn, new SystemEvent(At(day, 9), Core.View.SystemEvents.EventLog, 6008, 2, null, record++), zone);
            }
            foreach (var (day, provider, id, level, disk) in new[]
            {
                (days - 60, "disk", 153, 3, 1), (days - 41, "disk", 153, 3, 1), (days - 41, "stornvme", 129, 3, 1),
                (days - 20, "disk", 7, 2, 2), (days - 20, "disk", 7, 2, 2), (days - 19, "disk", 7, 2, 2), (days - 19, "Ntfs", 140, 3, 2),
                (days - 88, "disk", 51, 3, 3), (days - 88, "Ntfs", 140, 3, 3),
            })
                HealthDb.InsertEvent(conn, new SystemEvent(At(day, 14), provider, id, level, disk, record++), zone);

            HealthDb.SetMeta(conn, "last_backup_utc", HealthDb.Iso(now));
            HealthDb.SetMeta(conn, "demo", "true");
            tx.Commit();
        }

        var readings = HealthDb.CountReadings(conn);
        Console.WriteLine($"Invented {days} days ending {today:yyyy-MM-dd}: {readings:N0} readings of {drives.Length} drives in {dbPath}");
        Console.WriteLine("Point the app and the CLI at it, in PowerShell (set BOTH, or the real folders are used):");
        Console.WriteLine($"  $env:{AppPaths.DataDirVariable} = '{dataDir}'");
        Console.WriteLine($"  $env:{AppPaths.LocalDirVariable} = '{localDir}'");
        return 0;
    }

    /// <summary>Who might write and read, and how much of a day each: on the system drive, and on the other.</summary>
    private static readonly (string Identity, double SystemWrites, double SystemReads, double OtherWrites, double OtherReads)[] DemoApps =
    [
        ("sys:windows", 26, 14, 12, 10), (@"exe:C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", 17, 12, 0, 0),
        (@"exe:C:\Program Files\Google\Drive File Stream\GoogleDriveFS.exe", 8, 5, 14, 18), (@"exe:C:\Program Files\Microsoft VS Code\Code.exe", 7, 6, 3, 4),
        ("svc:wuauserv", 7, 5, 0, 0), (@"exe:C:\Program Files\nodejs\node.exe", 5, 5, 11, 12), (@"exe:C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MsMpEng.exe", 4, 22, 1, 25),
        (@"exe:C:\Program Files\Docker\Docker\Docker.exe", 4, 3, 0, 0), ("svc:DiagTrack", 2, 1, 0, 0), (@"exe:C:\Windows\System32\SearchIndexer.exe", 3, 4, 0, 1),
        (@"exe:C:\Users\Example\AppData\Local\Discord\app-1.0\Discord.exe", 3, 3, 0, 0), (@"exe:C:\Program Files\qBittorrent\qbittorrent.exe", 0.2, 0.5, 34, 12),
        (@"exe:C:\Program Files\obs-studio\bin\64bit\obs64.exe", 0.3, 1, 16, 2), (@"exe:C:\Program Files\VideoLAN\VLC\vlc.exe", 0.1, 0.5, 0.1, 9), (@"exe:C:\Windows\explorer.exe", 1.5, 3, 6, 5),
        (@"exe:C:\Program Files\Git\cmd\git.exe", 0.6, 1, 2, 2), (@"exe:C:\Program Files\7-Zip\7zG.exe", 0.8, 1, 0.9, 0.5), ("svc:BITS", 1.4, 0.3, 0, 0),
        (@"exe:C:\Program Files\Mozilla Firefox\firefox.exe", 2, 2, 0, 0), (@"exe:C:\Windows\System32\dllhost.exe", 0.2, 0.6, 0, 0),
    ];

    /// <summary>A day of one drive shared out among them, unevenly, adding up to what the drive counted.</summary>
    private static void InventApps(Microsoft.Data.Sqlite.SqliteConnection conn, Drive d, DateOnly date, double written, double read, Random rng)
    {
        var shares = DemoApps.Select(a => (a.Identity, W: (d.Letter == "C:" ? a.SystemWrites : a.OtherWrites) * Math.Exp(0.5 * Gaussian(rng)),
            R: (d.Letter == "C:" ? a.SystemReads : a.OtherReads) * Math.Exp(0.5 * Gaussian(rng)))).ToList();
        var (w, r) = (shares.Sum(s => s.W), shares.Sum(s => s.R));
        foreach (var s in shares.Where(s => s.W + s.R > 0))
            AppHistory.Keep(conn, d.Id, date, new NandWatch.AppTracer.Row(s.Identity, (long)(written * s.W / w), (long)(read * s.R / r)), _ => null);
    }

    /// <summary>A standard normal draw (Box-Muller), for writes and temperatures that wander plausibly.</summary>
    private static double Gaussian(Random rng) => Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
}
