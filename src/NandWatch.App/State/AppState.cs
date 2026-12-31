using Microsoft.Data.Sqlite;
using NandWatch.Core;
using NandWatch.Core.Data;
using NandWatch.Core.Query;
using NandWatch.Core.View;
using NandWatch.Windows.Collect;

namespace NandWatch.App.State;

/// <summary>
/// What the window knows about the history: where it is, whether it holds
/// anything, and when it changed. Pages read the database themselves
/// (IPage.Load, off the UI thread); this only says when to rebuild them.
/// The tray process has one of its own (<see cref="TrayProcess"/>), so
/// nothing here may create a WinUI object.
/// </summary>
/// <remarks>
/// <b>Live refresh</b> (Data Usage Native's): the live database's files are
/// watched, and 3 s after the last write the history's signature (readings,
/// the newest run and its state) is read. Only a change rebuilds the
/// page, so a checkpoint or the app's own read does not flash anything twice.
/// </remarks>
public sealed class AppState : IDisposable
{
    private FileSystemWatcher? _watcher;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _debounce;
    private string? _signature;

    public AppState() => Open();

    public string? DataDir { get; private set; }

    public string? DatabasePath => DataDir is null ? null : DatabaseIn(DataDir);

    /// <summary>
    /// For showing and reading only: when the folder's setting cannot be read,
    /// the default path, where a page finds no history. The collector asks
    /// <see cref="LiveFolder.Open"/>, which refuses to guess.
    /// </summary>
    public static string DatabaseIn(string dataDir)
    {
        try { return AppPaths.DatabasePath(dataDir); }
        catch (IOException) { return Path.Combine(AppPaths.DefaultLiveDir(dataDir), "nand-watch.db"); }
    }

    /// <summary>The history has been read once: until then, no data is not "no readings", only not known yet.</summary>
    public bool Loaded { get; private set; }

    /// <summary>The history has at least one reading.</summary>
    public bool HasData { get; private set; }

    /// <summary>Every drive in the history, by letter: the sidebar's rows.</summary>
    public IReadOnlyList<DriveEntry> Drives { get; private set; } = [];

    /// <summary>The newest good run, for the stall check.</summary>
    public DateTimeOffset? LastOk { get; private set; }

    /// <summary>The newest reading of any drive, for the line beside Sync now.</summary>
    public DateTimeOffset? LastReading { get; private set; }

    /// <summary>The hourly task is there and on. True when Task Scheduler could not be asked: then the usual hour stands.</summary>
    public bool Scheduled { get; private set; } = true;

    /// <summary>Raised on the UI thread after a reload: pages rebuild.</summary>
    public event Action? Changed;

    /// <summary>Re-reads where the data folder is (after the setup screen chose one).</summary>
    public void Open() => DataDir = AppPaths.DataDir;

    public async Task ReloadAsync()
    {
        var path = DatabasePath;
        var (hasData, lastOk, lastReading, scheduled, signature, drives) = await Task.Run(() =>
        {
            var on = CollectorTask.Query() is not ({ Exists: false } or { Enabled: false });
            if (path is null || !File.Exists(path)) return (false, (DateTimeOffset?)null, (DateTimeOffset?)null, on, (string?)null, (IReadOnlyList<DriveEntry>)[]);
            using var conn = HealthDb.OpenRead(path);
            return (HealthDb.CountReadings(conn) > 0, HealthQueries.Summary(conn).LastOk, HealthQueries.LastReading(conn), on, Signature(conn), Entries(conn));
        });
        Loaded = true;
        HasData = hasData;
        Drives = drives;
        LastOk = lastOk;
        LastReading = lastReading;
        Scheduled = scheduled;
        _signature = signature;
        Changed?.Invoke();
    }

    private static IReadOnlyList<DriveEntry> Entries(SqliteConnection conn) =>
    [
        .. Views.OverviewPage.Summaries(conn, DateTimeOffset.UtcNow).Select(d =>
        {
            var (status, kind) = Views.OverviewPage.StatusOf(d);
            return new DriveEntry(d.Drive.Id, string.Join(" ", d.Volumes.Select(v => v.Letter)), d.Drive.Title, status, kind);
        }).OrderBy(d => d.Letters.Length == 0).ThenBy(d => d.Letters, StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>
    /// One collector run, in this process, off the UI thread: the same code the
    /// hourly task runs. "app" on opening, "sync" for Sync now.
    /// </summary>
    public async Task<CollectResult?> CollectAsync(string trigger, bool backup, string? note = null)
    {
        if (DataDir is null) return null;
        var result = await Task.Run(() => Collector.Run(new CollectOptions(trigger, ForceBackup: backup, Note: note)));
        await ReloadAsync();
        return result;
    }

    /// <summary>
    /// Sync now, the window's and the tray's: every drive in full, and the
    /// backup. A drive whose health log only the elevated RST reader can get
    /// is read through it first, and the collection then takes its report in.
    /// The reader failing never stops the collection; it is said beside it.
    /// </summary>
    public async Task<SyncOutcome> SyncAsync()
    {
        var models = await Task.Run(NeedRst);
        var missed = models.Count == 0 ? null : await ReadThroughRstAsync(string.Join(", ", models));
        return new SyncOutcome(await CollectAsync("sync", backup: true, missed?.Text), missed);
    }

    /// <summary>The drives that refused their health log, when the reader that can get it is installed.</summary>
    private IReadOnlyList<string> NeedRst()
    {
        if (DatabasePath is not { } path || !File.Exists(path) || CollectorTask.Query(CollectorTask.RstReaderName) is not { Exists: true }) return [];
        try
        {
            using var conn = HealthDb.OpenRead(path);
            return [.. HealthQueries.Refusals(conn).Where(r => r.Request == Collector.HealthRequest).Select(r => Core.Drives.Ratings.DisplayName(r.Model)).Distinct()];
        }
        catch (SqliteException) { return []; }
    }

    /// <summary>
    /// Starts the elevated reader's task (no prompt: the user may run it) and
    /// waits for a newer report, at most half a minute; a run takes a second or
    /// two. Null when it came, else what to say.
    /// </summary>
    private static async Task<RstMissed?> ReadThroughRstAsync(string drives)
    {
        RstMissed Missed(string why, bool off = false) => new($"{drives}: the health log was not read. {why}", off);
        if (CollectorTask.Query(CollectorTask.RstReaderName) is { Enabled: false })
            return Missed($"The \"{CollectorTask.RstReaderName}\" task is turned off in Task Scheduler.", off: true);
        var before = ReportTime();
        if (CollectorTask.Run(CollectorTask.RstReaderName) is { } why) return Missed(why);
        for (var i = 0; i < 120; i++)
        {
            await Task.Delay(250);
            if (ReportTime() != before) return null;
            // A few seconds in and no longer running: it will write none.
            if (i > 20 && i % 4 == 0 && CollectorTask.Query(CollectorTask.RstReaderName) is { Running: false })
                return ReportTime() != before ? null : Missed("The RST reader ended without a new report. Sync Status shows its last result.");
        }
        return Missed("The RST reader did not finish within half a minute.");
    }

    private static DateTimeOffset? ReportTime()
    {
        try
        {
            return File.Exists(AppPaths.RstReport) ? Core.Nvme.RstReport.Parse(File.ReadAllText(AppPaths.RstReport))?.Finished : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Watches the live database; call on the UI thread, again after the data folder changes.</summary>
    public void Watch(Microsoft.UI.Dispatching.DispatcherQueue ui)
    {
        _watcher?.Dispose();
        _watcher = null;
        if (DatabasePath is not { } db || Path.GetDirectoryName(db) is not { } live || !Directory.Exists(live)) return;
        if (_debounce is null)
        {
            _debounce = ui.CreateTimer();
            _debounce.Interval = TimeSpan.FromSeconds(3);
            _debounce.IsRepeating = false;
            _debounce.Tick += async (_, _) => await RefreshIfChangedAsync();
        }
        var debounce = _debounce;
        _watcher = new FileSystemWatcher(live, "nand-watch.db*")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true,
        };
        void Poke(object? sender, FileSystemEventArgs e)
        {
            // Not the -shm file: every reader of a WAL database writes it,
            // this process's own signature read included, so each read
            // scheduled the next, one every three seconds for as long as the
            // app ran (found in Screen Time Native 2026-11-11, which has the
            // same watcher from Data Usage Native).
            if (e.Name?.EndsWith("-shm", StringComparison.OrdinalIgnoreCase) == true) return;
            ui.TryEnqueue(() =>
            {
                debounce.Stop();
                debounce.Start();
            });
        }
        _watcher.Changed += Poke;
        _watcher.Created += Poke;
    }

    private async Task RefreshIfChangedAsync()
    {
        if (DatabasePath is not { } path || !File.Exists(path)) return;
        try
        {
            var signature = await Task.Run(() =>
            {
                using var conn = HealthDb.OpenRead(path);
                return Signature(conn);
            });
            if (signature != _signature) await ReloadAsync();
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            // Mid-write: the next write pokes again.
        }
    }

    private static string Signature(SqliteConnection conn) => HealthQueries.Signature(conn);

    /// <summary>
    /// A line per drive for the tray's tooltip: "C: 30.6 GB written today, 111 GB
    /// yesterday". By letter, since the shell cuts a tooltip at 127 characters. A
    /// drive that is not healthy says so first; one with no write figures says only its state.
    /// </summary>
    public async Task<IReadOnlyList<string>> TrayLinesAsync()
    {
        if (DatabasePath is not { } path || !File.Exists(path)) return ["No history yet"];
        return await Task.Run(() =>
        {
            using var conn = HealthDb.OpenRead(path);
            var today = DateOnly.FromDateTime(DateTime.Now);
            return (IReadOnlyList<string>)Views.OverviewPage.Summaries(conn, DateTimeOffset.UtcNow).Select(d =>
            {
                var written = HealthQueries.Written(conn, d.Drive.Id);
                var interval = HealthQueries.HealthInterval(conn, d.Drive.Id);
                var newest = written.Count == 0 ? null
                    : DailyBytes.Newest(WriteHistory.Daily(written, written[0].LocalDate, today, interval).Days, today, interval == WriteHistory.DailyInterval);
                var (status, kind) = Views.OverviewPage.StatusOf(d);
                var name = d.Volumes.Count > 0 ? string.Join(" ", d.Volumes.Select(v => v.Letter)) : d.Drive.Title + ":";
                return $"{name} {string.Join(" · ", new[] { newest is null || kind != Theme.Ui.BadgeKind.Ok ? status : null, newest }.Where(x => x is not null))}";
            }).ToList();
        });
    }

    public void Dispose() => _watcher?.Dispose();
}

/// <summary>A drive as the sidebar shows it.</summary>
public sealed record DriveEntry(long Id, string Letters, string Title, string Status, Theme.Ui.BadgeKind Kind);

/// <param name="Missed">The drives' health log the RST reader did not bring; null when it did, or none needs it.</param>
public sealed record SyncOutcome(CollectResult? Result, RstMissed? Missed);

/// <param name="TurnedOff">The reader's task is disabled: someone's choice, so it is said but raises no dialog.</param>
public sealed record RstMissed(string Text, bool TurnedOff);
