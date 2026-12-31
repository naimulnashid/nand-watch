using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NandWatch.App.Controls;
using NandWatch.App.State;
using NandWatch.App.Theme;
using NandWatch.Core;
using NandWatch.Core.Apps;
using NandWatch.Core.Data;
using NandWatch.Core.Drives;
using NandWatch.Core.Query;
using NandWatch.Core.View;
using NandWatch.Windows.Collect;

namespace NandWatch.App.Views;

/// <param name="Task">The hourly task as Task Scheduler sees it; null when it could not be asked.</param>
public sealed record SyncData(HistorySummary Summary, IReadOnlyList<RunRow> Runs, IReadOnlyList<RefusalRow> Refusals, string DataDir,
    TaskInfo? Task = null, IReadOnlyList<AlertRow>? Alerts = null, TaskInfo? RstTask = null, DateTimeOffset? RstReport = null,
    int RunTotal = 0, int AlertTotal = 0, TaskInfo? AppTask = null, DateTimeOffset? AppsSaved = null);

/// <summary>
/// Whether collection is actually running: the last good run, the next, the
/// backup, the run log, and what each drive refused. The history only exists
/// if the collector runs, so a stalled one must be impossible to miss.
/// </summary>
public sealed class SyncPage(PageContext ctx) : IPage
{
    /// <summary>A run log may show 25 rows a page; every other table shows <see cref="Pages.PageSize"/> (rulebook: components, "Pager").</summary>
    private const int RunsPerPage = 25;

    private SyncData? _data;
    private DateTimeOffset _now = DateTimeOffset.UtcNow;
    private int _runsPage = 1, _alertsPage = 1;
    private static readonly Sort Newest = new("started", true);
    private Sort _runsSort = Newest, _refusalsSort = new("drive", false);

    public void Load()
    {
        _now = DateTimeOffset.UtcNow;
        using var conn = HealthDb.OpenRead(ctx.State.DatabasePath!);
        // Clamped here, so a page past the end (the history was restored from
        // an older backup) shows the last one.
        var runTotal = HealthQueries.RunCount(conn);
        var alertTotal = HealthQueries.AlertCount(conn);
        _runsPage = Pages.Clamp(_runsPage, Pages.Count(runTotal, RunsPerPage));
        _alertsPage = Pages.Clamp(_alertsPage, Pages.Count(alertTotal));
        _data = new SyncData(HealthQueries.Summary(conn), PageOfRuns(conn), HealthQueries.Refusals(conn), ctx.State.DataDir!,
            CollectorTask.Query(), HealthQueries.Alerts(conn, Pages.PageSize, (_alertsPage - 1) * Pages.PageSize), CollectorTask.Query(CollectorTask.RstReaderName), RstReportTime(),
            runTotal, alertTotal, CollectorTask.Query(CollectorTask.AppTracerName),
            HealthDb.GetMeta(conn, AppHistory.SavedKey) is { Length: > 0 } saved ? HealthDb.ParseIso(saved) : null);
    }

    /// <summary>
    /// The page of runs that shows. Newest first, only that page is read; any
    /// other order needs them all, about nine thousand a year.
    /// </summary>
    private IReadOnlyList<RunRow> PageOfRuns(Microsoft.Data.Sqlite.SqliteConnection conn)
    {
        var skip = (_runsPage - 1) * RunsPerPage;
        if (_runsSort == Newest) return HealthQueries.Runs(conn, RunsPerPage, skip);
        return [.. Tables.Rows(HealthQueries.Runs(conn, int.MaxValue), r => _runsSort.Key switch
        {
            "trigger" => TriggerName(r.Trigger),
            "status" => r.Status,
            "drives" => r.DrivesRead,
            "time" => r.DurationMs,
            "backup" => r.Backup,
            "notes" => r.Error,
            _ => r.Id,
        }, _runsSort.Desc).Skip(skip).Take(RunsPerPage)];
    }

    /// <summary>A table with its pager under it. A press loads that page of rows and redraws in place.</summary>
    private StackPanel Paged(UIElement rows, int page, int total, string noun, int pageSize, Action<int> set, PageOrder order = PageOrder.Time)
    {
        var pager = new Pager(page, total, noun, order, pageSize);
        pager.PageChanged += to =>
        {
            set(to);
            ctx.Redraw();
        };
        var body = new StackPanel();
        body.Children.Add(rows);
        body.Children.Add(pager);
        return body;
    }

    public void Placeholder()
    {
        _now = DateTimeOffset.UtcNow;
        _data = Views.Placeholder.Sync(_now);
    }

    public UIElement Build()
    {
        var d = _data!;
        var zone = TimeZoneInfo.Local;
        var page = new StackPanel();
        // The task is what collects; without it the history stops at the last time the app was open.
        if (d.Task is { Exists: false })
            page.Children.Add(Spaced(Parts.Alert("The hourly task is not registered",
                $"Nothing is collected unless the app is open. Run scripts\\Install.ps1 again to register \"{CollectorTask.Name}\".")));
        else if (d.Task is { Enabled: false })
            page.Children.Add(Spaced(Parts.Alert("The hourly task is disabled",
                $"Nothing is collected unless the app is open. Enable \"{CollectorTask.Name}\" in Task Scheduler, or run scripts\\Install.ps1 again.")));

        // On schedule within 75 minutes of the last good run; late up to six
        // hours (a laptop asleep); stalled past that while the PC is in use.
        var age = d.Summary.LastOk is { } ok ? _now - ok : (TimeSpan?)null;
        var (state, kind) = age switch
        {
            null => ("No good run yet", Ui.BadgeKind.Bad),
            { TotalMinutes: < 75 } => ("On schedule", Ui.BadgeKind.Ok),
            { TotalHours: < 6 } => ("Late", Ui.BadgeKind.Caution),
            _ => ("Stalled", Ui.BadgeKind.Bad),
        };
        var status = new StackPanel { Spacing = 10 };
        status.Children.Add(Parts.TextValue(d.Summary.LastOk is { } last ? Format.Headline(last, _now, zone) : "Never"));
        var badge = Ui.Badge(state, kind);
        badge.HorizontalAlignment = HorizontalAlignment.Left; // a StackPanel would stretch it across the card
        status.Children.Add(badge);

        var cards = Parts.Grid(240,
            Parts.FigureCard(LineIcon.History, "Last good run", status, d.Summary.LastOk is { } l ? $"{Format.Stamp(l, zone)} · {Format.Ago(l, _now)}" : null),
            Parts.FigureCard(LineIcon.CalendarClock, "Next run", Parts.TextValue(NextRun(d, zone)), NextRunLine(d), 40),
            Parts.FigureCard(LineIcon.DatabaseBackup, "Backup", Parts.TextValue(d.Summary.LastBackup is { } b ? Format.Headline(b, _now, zone) : "Never"),
                d.Summary.LastBackup is { } b2 ? $"{Format.Stamp(b2, zone)} · {Format.Ago(b2, _now)}" : null, 80, "Written once a day and on Sync now, as one complete file."),
            Parts.FigureCard(LineIcon.Activity, "Readings", Parts.CountValue(d.Summary.Readings),
                $"Over {Format.Count(d.Summary.Runs)} {(d.Summary.Runs == 1 ? "run" : "runs")}" + (d.Summary.First is { } first ? $" since {Format.Date(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(first, zone).DateTime))}" : ""), 120));
        cards.Margin = new Thickness(0, 0, 0, 18.4); // the gap a panel keeps below itself
        page.Children.Add(cards);

        // Alerts before the runs: the run table is long, and an alert is what needs seeing.
        page.Children.Add(Ui.Panel("Alerts", null, null, d.AlertTotal == 0 ? AlertsList([], zone) : Paged(AlertsList(d.Alerts ?? [], zone), _alertsPage, d.AlertTotal, "alerts", Pages.PageSize, to => _alertsPage = to)));
        page.Children.Add(Ui.Panel("Runs", null, null, Paged(RunsTable(d.Runs, zone), _runsPage, d.RunTotal, "runs", RunsPerPage, to => _runsPage = to,
            _runsSort == Newest ? PageOrder.Time : PageOrder.Rank)));
        if (d.RstTask is { Exists: true } || d.Refusals.Any(r => r.Request == Windows.Collect.Collector.HealthRequest))
            page.Children.Add(RstPanel(d, zone));
        if (d.AppTask is { Exists: true }) page.Children.Add(TracerPanel(d.AppTask, d.AppsSaved, zone));
        if (d.Refusals.Count > 0)
            page.Children.Add(Ui.Panel("Requests a drive refused", null, null, RefusalsTable(d.Refusals, zone)));
        page.Children.Add(Ui.Panel("Where things are", null, null, Places(d.DataDir)));
        return page;
    }

    private static DateTimeOffset? RstReportTime()
    {
        try { return File.Exists(AppPaths.RstReport) ? Core.Nvme.RstReport.Parse(File.ReadAllText(AppPaths.RstReport))?.Finished : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// The elevated RST reader, for drives Intel RST will not pass on to a
    /// standard user: shown once such a drive exists, or the reader does.
    /// </summary>
    private Border RstPanel(SyncData d, TimeZoneInfo zone)
    {
        var body = new StackPanel { Spacing = 10 };
        if (d.RstTask is not { Exists: true } t)
        {
            body.Children.Add(Parts.Note("Not installed. scripts\\Install.ps1 -RstReader installs it under Program Files with a daily task, behind one administrator approval. Check what it reads first: see the README."));
            return Ui.Panel("Intel RST reader", null, null, body);
        }
        string? Line(string label, string? value) => value is null ? null : $"{label}: {value}";
        foreach (var line in new[]
        {
            Line("Task", t.Enabled ? "installed, daily at 12:37 and on Sync now, as SYSTEM" : "installed but disabled in Task Scheduler"),
            Line("Last run", t.LastRun is { } last ? Format.When(last, _now, zone) + (t.LastResult is 0 or 0x41301 ? "" : $", result 0x{t.LastResult:X}") : "never"),
            Line("Next run", t.NextRun is { } next ? Format.When(next, _now, zone) : null),
            Line("Its newest report", d.RstReport is { } r ? Format.When(r, _now, zone) : "none yet"),
        }.OfType<string>())
            body.Children.Add(Ui.Text(line, TextStyle.Small, 400, OnyxTheme.TextDimBrush, wrap: true));
        return Ui.Panel("Intel RST reader", null, null, body);
    }

    /// <summary>The optional app tracer, once installed. It never stops while the PC is on, so one that has is said in amber.</summary>
    private Border TracerPanel(TaskInfo task, DateTimeOffset? saved, TimeZoneInfo zone)
    {
        var body = new StackPanel { Spacing = 10 };
        void Line(string text, bool warn = false) => body.Children.Add(Ui.Text(text, TextStyle.Small, 400, warn ? OnyxTheme.WarningBrush : OnyxTheme.TextDimBrush, wrap: true));
        if (task.Running) Line("Task: running, as SYSTEM");
        else Line(task.Enabled ? $"Task: not running{(task.LastResult is 0 or 0x41301 ? "" : $", result 0x{task.LastResult:X}")}. It starts again within the hour." : "Task: disabled in Task Scheduler. No app is recorded.", warn: true);
        Line($"Newest totals taken in: {(saved is { } s ? Format.When(s, _now, zone) : "none yet")}");
        return Ui.Panel("App tracer", null, null, body);
    }

    private static Border Spaced(Border alert)
    {
        alert.Margin = new Thickness(0, 0, 0, 18.4);
        return alert;
    }

    /// <summary>Task Scheduler's own next run when it can be asked; else the schedule's (seven past the hour).</summary>
    private string NextRun(SyncData d, TimeZoneInfo zone) => d.Task switch
    {
        { Exists: false } or { Enabled: false } => "Off",
        { NextRun: { } next } => Format.Headline(next, _now, zone),
        _ => OverviewPage.NextRun(_now).ToString("HH:mm"),
    };

    /// <summary>The schedule, and the task's last result when it was not a success (0) or "still running" (0x41301).</summary>
    private static string NextRunLine(SyncData d) => d.Task is { Exists: false } ? "Its task is not registered"
        : d.Task is { Enabled: false } ? "Its task is disabled in Task Scheduler"
        : "Hourly at seven past, and at sign-in" + (d.Task is { Exists: true, LastResult: not 0 and not 0x41301 } t
            ? $". The task's last result was 0x{t.LastResult:X}."
            : "");

    private UIElement AlertsList(IReadOnlyList<AlertRow> alerts, TimeZoneInfo zone)
    {
        if (alerts.Count == 0) return Parts.Note("No alerts. A notification is raised when a drive's health changes for the worse, it writes or reads far more than usual, or collection fails.");
        var list = new StackPanel { Spacing = 14 };
        foreach (var a in alerts)
        {
            var row = new Grid { ColumnSpacing = 16 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(Parts.MonoCell(Format.Stamp(a.At, zone)));
            var badge = a.Level == AlertLevel.Critical ? Ui.Badge("Critical", Ui.BadgeKind.Bad) : Ui.Badge("Warning", Ui.BadgeKind.Caution);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            badge.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(badge, 1);
            row.Children.Add(badge);
            var text = new StackPanel { Spacing = 3 };
            text.Children.Add(Ui.Text(a.Title, TextStyle.Small, 600, wrap: true));
            text.Children.Add(Ui.Text(a.Body, TextStyle.Small, 400, OnyxTheme.TextDimBrush, wrap: true));
            Grid.SetColumn(text, 2);
            row.Children.Add(text);
            list.Children.Add(row);
        }
        return list;
    }

    private UIElement RunsTable(IReadOnlyList<RunRow> runs, TimeZoneInfo zone)
    {
        Column Head(string header, string key, bool words = false, bool star = false, int hide = 0) => Column.Sorted(header, key, _runsSort, to =>
        {
            _runsSort = to;
            _runsPage = 1;
            ctx.Redraw();
        }, numeric: !words, left: words || key == "started", star: star, hide: hide);
        var table = new DataTable([Head("Started", "started"), Head("Trigger", "trigger", words: true), Head("Status", "status", words: true),
            Head("Drives", "drives", hide: 1), Head("Time", "time", hide: 2), Head("Backup", "backup", words: true), Head("Notes", "notes", words: true, star: true)]);
        foreach (var r in runs)
        {
            var kind = r.Status switch { "ok" => Ui.BadgeKind.Ok, "partial" => Ui.BadgeKind.Caution, "running" => Ui.BadgeKind.Plain, _ => Ui.BadgeKind.Bad };
            var notes = DataTable.Cell(r.Error ?? "", OnyxTheme.TextDimBrush, numeric: false);
            if (r.Error is { } e) Ui.SetTip(notes, e);
            table.AddRow([
                Parts.MonoCell(Format.Stamp(r.Started, zone)),
                DataTable.Cell(TriggerName(r.Trigger), OnyxTheme.TextDimBrush, numeric: false),
                Ui.Badge(r.Status == "ok" ? "OK" : Sentence(r.Status), kind),
                DataTable.Cell(r.DrivesRead.ToString()),
                DataTable.Cell(r.DurationMs is { } ms ? $"{ms} ms" : "", OnyxTheme.TextDimBrush),
                DataTable.Cell(r.Backup switch { null => "–", "ok" => "OK", var other => Sentence(other) },
                    r.Backup switch { null => OnyxTheme.TextFaintBrush, "ok" => OnyxTheme.TextDimBrush, _ => OnyxTheme.DangerBrush }, numeric: false),
                notes,
            ]);
        }
        return table.BuildAbovePager();
    }

    /// <summary>Why a run happened, as its log line keeps it, in words.</summary>
    private static string TriggerName(string trigger) => trigger switch
    {
        "app" => "App opened",
        "sync" => "Sync now",
        "rst" => "RST read",
        "cli" => "Command line",
        "logon" => "Sign-in",
        _ => Sentence(trigger),
    };

    private static string Sentence(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private UIElement RefusalsTable(IReadOnlyList<RefusalRow> refusals, TimeZoneInfo zone)
    {
        Column Head(string header, string key, bool numeric = false, bool star = false, int hide = 0) => Column.Sorted(header, key, _refusalsSort, to =>
        {
            _refusalsSort = to;
            ctx.Redraw();
        }, numeric, left: numeric ? null : true, star: star, hide: hide);
        var table = new DataTable([Head("Drive", "drive"), Head("Request", "request"), Head("Since", "since", numeric: true), Head("Firmware", "firmware", hide: 1), Head("What Windows said", "said", star: true)]);
        foreach (var r in Tables.Rows(refusals, x => _refusalsSort.Key switch
        {
            "request" => x.Request,
            "since" => x.First,
            "firmware" => x.Firmware,
            "said" => x.Error,
            _ => Ratings.DisplayName(x.Model),
        }, _refusalsSort.Desc))
        {
            // Refusals recorded before 2026-10-24's fix carry Windows' full stop before the "; ".
            var error = r.Error.Replace(".; ", "; ");
            var said = DataTable.Cell(error, OnyxTheme.TextDimBrush, numeric: false);
            Ui.SetTip(said, error);
            table.AddRow([DataTable.Cell(Ratings.DisplayName(r.Model), numeric: false), DataTable.Cell(r.Request, numeric: false), Parts.MonoCell(Format.Stamp(r.First, zone)),
                Parts.MonoCell(r.Firmware), said]);
        }
        return table.Build();
    }

    private static UIElement Places(string dataDir)
    {
        var stack = new StackPanel { Spacing = 12 };
        void Row(string label, string path, string? folder)
        {
            var grid = new Grid { ColumnSpacing = 16 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(Ui.Text(label, TextStyle.Small, 500, OnyxTheme.TextDimBrush));
            var p = Parts.MonoCell(path);
            Ui.SetTip(p, path);
            Grid.SetColumn(p, 1);
            grid.Children.Add(p);
            if (folder is not null)
            {
                var open = Ui.Link("Open", () => Shell.OpenFolder(folder));
                Grid.SetColumn(open, 2);
                grid.Children.Add(open);
            }
            stack.Children.Add(grid);
        }
        var database = AppState.DatabaseIn(dataDir);
        Row("History", database, Path.GetDirectoryName(database));
        Row("Backup", AppPaths.BackupPath(dataDir), dataDir);
        Row("Collector log", Path.Combine(AppPaths.LogsDir, "collector.log"), AppPaths.LogsDir);
        return stack;
    }
}
