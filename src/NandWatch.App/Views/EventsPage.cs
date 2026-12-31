using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NandWatch.App.Controls;
using NandWatch.App.Theme;
using NandWatch.Core.Data;
using NandWatch.Core.Query;
using NandWatch.Core.View;

namespace NandWatch.App.Views;

public sealed record EventsData(IReadOnlyList<DriveRow> Drives, IReadOnlyDictionary<int, long> Disks, IReadOnlyList<EventGroup> Storage, IReadOnlyList<ShutdownDay> Shutdowns);

/// <summary>
/// What Windows logged about the drives: storage warnings and errors grouped
/// by disk, and unexpected shutdowns by day beside each drive's own count.
/// The collector copies them from the System log every hour, so they outlive
/// the log's rollover and a Windows reset.
/// </summary>
public sealed class EventsPage(PageContext ctx) : IPage
{
    private EventsData? _d;
    private int _shutdownPage = 1;
    // Worst first, and newest first. The storage tables share one sort: they are one list, cut by disk.
    private Sort _storageSort = new("level", true), _shutdownSort = new("day", true);
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    public void Load()
    {
        _now = DateTimeOffset.UtcNow;
        using var conn = HealthDb.OpenRead(ctx.State.DatabasePath!);
        var drives = HealthQueries.Drives(conn);
        var disks = HealthQueries.DiskNumbers(conn);
        var storage = HealthQueries.StorageEvents(conn);
        var shutdowns = HealthQueries.UnsafeShutdowns(conn, drives.Select(d => d.Id).Where(id => ctx.Drive is null || id == ctx.Drive));
        // One drive: what names its disk. What names another, or none, is with all the drives.
        if (ctx.Drive is { } only) storage = [.. storage.Where(g => g.Disk is { } n && disks.TryGetValue(n, out var id) && id == only)];
        _d = new EventsData(drives, disks, storage, shutdowns);
    }

    public void Placeholder()
    {
        _now = DateTimeOffset.UtcNow;
        var drive = Views.Placeholder.Drives(_now)[0].Drive;
        _d = new EventsData([drive], new Dictionary<int, long> { [0] = drive.Id },
            [new EventGroup(0, "disk", 153, 3, 4, _now.AddDays(-20), _now.AddDays(-2))],
            Enumerable.Range(0, 5).Select(i => new ShutdownDay(DateOnly.FromDateTime(_now.LocalDateTime).AddDays(-i * 7), 1, new Dictionary<long, long> { [drive.Id] = 1 })).ToList());
    }

    public UIElement Build()
    {
        var d = _d!;
        var zone = TimeZoneInfo.Local;
        var page = new StackPanel();
        page.Children.Add(StoragePanel(d, zone));
        page.Children.Add(ShutdownPanel(d));
        return page;
    }

    private string DiskName(EventsData d, int? disk) => disk switch
    {
        null => "No disk named",
        { } n when d.Disks.TryGetValue(n, out var id) && d.Drives.FirstOrDefault(x => x.Id == id) is { } drive => $"{drive.Title} (disk {n})",
        { } n => $"Disk {n}",
    };

    private Border StoragePanel(EventsData d, TimeZoneInfo zone)
    {
        if (d.Storage.Count == 0)
            return Ui.Panel("Storage errors and warnings", null, null, Parts.Note(ctx.Drive is null
                ? "None kept: Windows has logged no storage warning or error for as far back as its log reached."
                : "None kept for this drive. Any that name another disk are under All drives."));
        var body = new StackPanel { Spacing = 22 };
        foreach (var disk in d.Storage.GroupBy(g => g.Disk))
        {
            var block = new StackPanel { Spacing = 8 };
            var head = Ui.Text(DiskName(d, disk.Key), TextStyle.Body, 600);
            block.Children.Add(head);
            if (disk.Key is { } n && !d.Disks.ContainsKey(n))
                block.Children.Add(Parts.Note("Not one of the drives this app reads: removable, or no longer attached."));
            Column Head(string header, string key, bool numeric = true, bool? left = null, int hide = 0) => Column.Sorted(header, key, _storageSort, to =>
            {
                _storageSort = to;
                ctx.Redraw();
            }, numeric, left, hide: hide);
            var table = new DataTable([Head("Event", "event", numeric: false), Head("Level", "level", left: true), Head("Count", "count"), Head("First", "first", hide: 1), Head("Last", "last")]);
            // Windows numbers its levels from the worst down, so the sign turns.
            foreach (var g in Tables.Rows(disk, x => _storageSort.Key switch
            {
                "event" => SystemEvents.Describe(x.Provider, x.Id),
                "count" => x.Count,
                "first" => x.First,
                "last" => x.Last,
                _ => -x.Level,
            }, _storageSort.Desc))
            {
                var badge = g.Level <= 2 ? Ui.Badge(SystemEvents.Level(g.Level), Ui.BadgeKind.Bad) : Ui.Badge(SystemEvents.Level(g.Level), Ui.BadgeKind.Caution);
                badge.HorizontalAlignment = HorizontalAlignment.Left;
                var what = DataTable.Cell(SystemEvents.Describe(g.Provider, g.Id), numeric: false);
                Ui.SetTip(what, $"{g.Provider}, event {g.Id}");
                table.AddRow([what, badge, DataTable.Cell(Format.Count(g.Count)),
                    Parts.MonoCell(Format.Stamp(g.First, zone)), Parts.MonoCell(Format.Stamp(g.Last, zone))]);
            }
            block.Children.Add(table.Build());
            body.Children.Add(block);
        }
        return Ui.Panel("Storage errors and warnings", null, null, body);
    }

    private Border ShutdownPanel(EventsData d)
    {
        if (d.Shutdowns.Count == 0)
            return Ui.Panel("Unsafe shutdowns", null, null, Parts.Note("None recorded since the history began."));
        // A column per drive whose counter is read (its health log); others have none.
        var counted = d.Drives.Where(x => d.Shutdowns.Any(s => s.Drives.ContainsKey(x.Id))).ToList();
        Column Head(string header, string key, string tip) => Column.Sorted(header, key, _shutdownSort, to =>
        {
            _shutdownSort = to;
            _shutdownPage = 1;
            ctx.Redraw();
        }, tip: (header, tip));
        // What each column counts is in its header's tooltip, not in a paragraph over the table.
        var columns = new List<Column>
        {
            Head("Day", "day", "The day each was seen, which is the next start."),
            Head("Windows", "windows", "Windows did not shut down cleanly: Kernel-Power 41 or EventLog 6008."),
        };
        columns.AddRange(counted.Select(x => Head(x.Title, $"drive-{x.Id}",
            "The drive lost power without being told first, from its own Unsafe Shutdowns counter. A count with no Windows record often means power was cut while Windows slept or hibernated.")));
        var table = new DataTable(columns);
        _shutdownPage = Pages.Clamp(_shutdownPage, Pages.Count(d.Shutdowns.Count));
        var days = Tables.Rows(d.Shutdowns, x => _shutdownSort.Key switch
        {
            "day" => x.Date,
            "windows" => x.Windows > 0 ? x.Windows : null,
            var key => counted.FirstOrDefault(c => key == $"drive-{c.Id}") is { } c && x.Drives.TryGetValue(c.Id, out var n) ? n : null,
        }, _shutdownSort.Desc);
        foreach (var day in days.Skip((_shutdownPage - 1) * Pages.PageSize).Take(Pages.PageSize))
        {
            var cells = new List<UIElement?>
            {
                Parts.MonoCell(Format.Date(day.Date)),
                DataTable.Cell(day.Windows > 0 ? Format.Count(day.Windows) : "–", day.Windows > 0 ? null : OnyxTheme.TextFaintBrush),
            };
            cells.AddRange(counted.Select(x => (UIElement?)DataTable.Cell(day.Drives.TryGetValue(x.Id, out var n) ? "+" + Format.Count(n) : "–", day.Drives.ContainsKey(x.Id) ? null : OnyxTheme.TextFaintBrush)));
            table.AddRow(cells);
        }
        // By day, newest first, the pager's ends read Newest and Oldest; in any other order, First and Last.
        var pager = new Pager(_shutdownPage, d.Shutdowns.Count, "days", _shutdownSort is { Key: "day", Desc: true } ? PageOrder.Time : PageOrder.Rank);
        pager.PageChanged += to =>
        {
            _shutdownPage = to;
            ctx.Redraw();
        };
        var body = new StackPanel();
        body.Children.Add(table.BuildAbovePager());
        body.Children.Add(pager);
        return Ui.Panel("Unsafe shutdowns", null, null, body);
    }
}
