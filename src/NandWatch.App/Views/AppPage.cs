using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using NandWatch.App.Charting;
using NandWatch.App.Controls;
using NandWatch.App.Theme;
using NandWatch.Core;
using NandWatch.Core.Apps;
using NandWatch.Core.Data;
using NandWatch.Core.Naming;
using NandWatch.Core.Query;
using NandWatch.Core.View;
using Column = NandWatch.App.Controls.Column;

namespace NandWatch.App.Views;

/// <param name="Book">Every app over the whole history: the days recorded, and what this one's share is of.</param>
public sealed record AppPageData(AppBook Book, string Key, IReadOnlyList<(long Id, string Label)> Drives,
    IReadOnlyDictionary<string, string> Colors, IReadOnlyDictionary<string, AppIcon> Logos);

/// <summary>
/// One app: what it wrote and read, by day and by drive, and the programs
/// counted as it. Data Usage's app page, for disks.
/// </summary>
public sealed class AppPage(PageContext ctx, string key) : IPage
{
    private AppPageData? _d;
    private bool _reads;
    private int _days;
    private Sort _sort = new("written", true);

    public Route Back { get; } = new(PageKind.Apps);

    public void Load()
    {
        using var conn = HealthDb.OpenRead(ctx.State.DatabasePath!);
        var book = AppHistory.Read(conn);
        if (!book.Apps.ContainsKey(key)) throw new InvalidOperationException("That app is not in the history.");
        var colors = book.Colors();
        var logos = AppsPage.Logos(ctx, book);
        // Its days, its share and its programs are the chosen drive's; its colour is its own everywhere.
        if (ctx.Drive is { } only) book = book.Where(r => r.DriveId == only);
        _d = new AppPageData(book, key, [.. HealthQueries.Drives(conn).Select(d => (d.Id, AppsPage.DriveLabel(conn, d)))], colors, logos);
    }

    public void Placeholder() => _d = Views.Placeholder.App();

    public UIElement Build()
    {
        var d = _d!;
        var app = d.Book.Apps[d.Key];
        var rows = d.Book.Rows.Where(r => r.Key == d.Key).ToList();
        var use = d.Book.Uses().FirstOrDefault(a => a.Key == d.Key) ?? new AppUse(d.Key, app.Name, 0, 0, 0, null, app.BaseName, app.Hidden);
        var page = new StackPanel();
        page.Children.Add(Head(d, app, use));

        var days = Math.Max(1, use.Days);
        var written = d.Book.Rows.Sum(r => r.Written);
        var read = d.Book.Rows.Sum(r => r.Read);
        Border Card(string icon, string label, double bytes, string sub, int delay)
        {
            var (value, unit) = Format.Bytes(bytes);
            return Parts.FigureCard(icon, label, Parts.TextValue($"{value} {unit}"), sub, delay);
        }
        string Share(long of, long all, string verb) => all > 0 ? $"{Format.Percent(100.0 * of / all)} of all bytes {verb}" : "";
        var cards = Parts.Grid(250,
            Card(LineIcon.Pencil, "Written", use.Written, Share(use.Written, written, "written"), 0),
            Card(LineIcon.ArrowDownToLine, "Read", use.Read, Share(use.Read, read, "read"), 40),
            Card(LineIcon.ChartColumn, "Written per day", (double)use.Written / days, $"Over {use.Days} active {(use.Days == 1 ? "day" : "days")}", 80),
            Card(LineIcon.ChartLine, "Read per day", (double)use.Read / days, $"Over {use.Days} active {(use.Days == 1 ? "day" : "days")}", 120));
        cards.Margin = new Thickness(0, 0, 0, 18.4); // the gap a panel keeps below itself
        page.Children.Add(cards);

        page.Children.Add(OnyxRedrawable.Of((redraw, rise) => PerDay(d, redraw, rise)));
        if (rows.Select(r => r.DriveId).Distinct().Count() > 1) page.Children.Add(ByDrive(d, rows));
        page.Children.Add(Activity(d));
        page.Children.Add(OnyxRedrawable.Of((redraw, rise) => Programs(d, rows, redraw, rise)));
        return page;
    }

    private Grid Head(AppPageData d, AppInfo app, AppUse use)
    {
        var head = new Grid { ColumnSpacing = 16, Margin = new Thickness(0, 0, 0, 30) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var back = Ui.Link("\u2190 Apps", () => ctx.Navigate(Back));
        back.Margin = new Thickness(0, 0, 0, 12);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumnSpan(back, 3);
        head.Children.Add(back);
        void Put(FrameworkElement e, int column)
        {
            e.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(e, 1);
            Grid.SetColumn(e, column);
            head.Children.Add(e);
        }
        var logo = d.Logos.GetValueOrDefault(app.Name);
        Put(AppIconView.Create(app.Name, AppInk.Of(d.Colors, app.Name), logo, use.Path, 44), 0);
        var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11 };
        var title = Ui.Text(app.Name, TextStyle.H1, 600, spacing: -0.02);
        AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        if (app.Key == AppIdentity.Windows) Ui.SetTip(title, AppsPage.WhatWindowsIs);
        name.Children.Add(title);
        if (app.Hidden)
        {
            var badge = Ui.Badge("Hidden");
            badge.VerticalAlignment = VerticalAlignment.Center;
            name.Children.Add(badge);
        }
        Put(name, 1);
        var edit = Ui.Button(LineIcon.Of(LineIcon.Pencil, OnyxTheme.TextBrush, 18), padding: new Thickness(10), onPage: true);
        AutomationProperties.SetName(edit, "Edit app");
        Ui.SetTip(edit, "Edit the app's name, colour and logo, hide it, or merge it into another");
        edit.Click += async (_, _) =>
        {
            var others = d.Book.Uses().Where(a => a.Key != app.Key).ToList();
            var own = logo is not null && AppIcons.IsNamedFor(logo.Path, app.BaseName);
            if (await AppDialog.Show(ctx, app, others, AppColors.Of(d.Colors, app.Name), own) is not { } next) return;
            if (next == app.Key) ctx.Redraw();
            else ctx.Navigate(new Route(PageKind.App, App: next));
        };
        Put(edit, 2);
        return head;
    }

    private Border PerDay(AppPageData d, Action redraw, bool rise)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var (of, other) = _reads ? (new Func<AppDay, long>(r => r.Read), new Func<AppDay, long>(r => r.Written)) : (r => r.Written, r => r.Read);
        var points = d.Book.Daily(d.Key, of, today);
        var others = d.Book.Daily(d.Key, other, today).ToDictionary(p => p.Date, p => p.Value);
        if (_days > 0) points = [.. points.TakeLast(_days)];
        var chart = new TrendChart(points, Format.BytesText, iso => Format.DayLong(Heatmap.Parse(iso)), Axes.ByteTick, iso => Format.DayShort(Heatmap.Parse(iso)), height: 280,
            details: p => others.GetValueOrDefault(p.Date) is { } o ? new TooltipDetail([new(_reads ? "Written" : "Read", Format.BytesText(o))], null) : null);
        var measure = AppsPage.Measure(_reads, reads =>
        {
            _reads = reads;
            redraw();
        });
        var range = RangePicker.Create("Per day range", [30, 90, 0], _days, v =>
        {
            _days = v;
            redraw();
        });
        // One day is a dot too small to see, and no line.
        UIElement body = points.Count > 1 ? chart : Parts.Note("The line starts with the second day recorded.");
        return Ui.Panel(_reads ? "Read per day" : "Written per day", null, OnyxSwitch.Aside(measure, range), body, rise);
    }

    private static Border ByDrive(AppPageData d, IReadOnlyList<AppDay> rows)
    {
        var table = new DataTable([new Column("Drive"), new Column("Written"), new Column("Read")]);
        foreach (var g in rows.GroupBy(r => r.DriveId).OrderByDescending(g => g.Sum(r => r.Written)))
            table.AddRow([DataTable.Cell(d.Drives.FirstOrDefault(x => x.Id == g.Key).Label ?? "Another drive", numeric: false),
                DataTable.Cell(Format.BytesText(g.Sum(r => r.Written))), DataTable.Cell(Format.BytesText(g.Sum(r => r.Read)))]);
        return Ui.Panel("By drive", null, null, table.Build());
    }

    /// <summary>Bytes written a day since the tracer began, as on a drive's page. An app's days differ far more than a drive's, so the scale is the root's.</summary>
    private static Border Activity(AppPageData d)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var daily = d.Book.Daily(d.Key, r => r.Written, today).Where(p => p.Value is not null).Select(p => (p.Date, (long)p.Value!)).ToList();
        var read = d.Book.Daily(d.Key, r => r.Read, today).ToDictionary(p => p.Date, p => p.Value);
        var blocks = DailyBytes.Blocks(daily, today);
        var map = new HeatmapKey(blocks, daily.Count == 0 ? 0 : daily.Max(p => p.Item2), v => Format.BytesText(v), HeatmapScale.Root);
        var body = new StackPanel();
        foreach (var block in blocks)
        {
            var head = new Grid { Margin = new Thickness(7, body.Children.Count == 0 ? 0 : 22, 7, 4) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(Ui.Text(Heatmap.BlockLabel(block), TextStyle.Small, 600));
            var total = Ui.Text(Format.BytesText(block.Total), TextStyle.Small, 500, OnyxTheme.TextDimBrush, numeric: true);
            Grid.SetColumn(total, 1);
            head.Children.Add(total);
            body.Children.Add(head);
            body.Children.Add(new HeatmapView(block, map, iso => Format.DayLong(Heatmap.Parse(iso)),
                details: iso => read.GetValueOrDefault(iso) is { } r ? new TooltipDetail([new("Read", Format.BytesText(r))], null) : null));
        }
        var active = blocks.Sum(b => b.ActiveDays);
        body.Children.Add(HeatmapView.Legend(map, $"{Format.BytesText(blocks.Sum(b => b.Total))} written across {active} active {(active == 1 ? "day" : "days")}"));
        return Ui.Panel("Activity", null, null, body);
    }

    /// <summary>What is counted as this app, so a merge is never silent; one the owner merged in can be taken out again.</summary>
    private Border Programs(AppPageData d, IReadOnlyList<AppDay> rows, Action redraw, bool rise)
    {
        Column Head(string header, string sort, bool numeric = true, bool? left = null, int hide = 0) => Column.Sorted(header, sort, _sort, to =>
        {
            _sort = to;
            redraw();
        }, numeric, left, hide: hide);
        var merged = rows.Any(r => r.OwnKey != r.Key);
        var columns = new List<Column> { Head("Program", "program", numeric: false), Head("Written", "written"), Head("Read", "read") };
        if (merged) columns.Add(new Column(""));
        var table = new DataTable(columns);
        var programs = rows.GroupBy(r => (r.OwnKey, r.Program)).Select(g => (g.Key.OwnKey, g.Key.Program, Written: g.Sum(r => r.Written), Read: g.Sum(r => r.Read),
            Files: g.Select(r => r.Identity).Distinct(StringComparer.OrdinalIgnoreCase).Select(i => i[(i.IndexOf(':') + 1)..]).Order(StringComparer.OrdinalIgnoreCase).ToList())).ToList();
        foreach (var p in Tables.Rows(programs, p => _sort.Key switch { "program" => p.Program, "read" => p.Read, _ => p.Written }, _sort.Desc))
        {
            var name = DataTable.Cell(p.Program, numeric: false);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            if (d.Key != AppIdentity.Windows)
                Ui.SetTip(name, string.Join("\n", p.Files.Take(12)) + (p.Files.Count > 12 ? $"\nand {p.Files.Count - 12} more" : ""));
            var cells = new List<UIElement?> { name, DataTable.Cell(Format.BytesText(p.Written)), DataTable.Cell(Format.BytesText(p.Read)) };
            if (merged) cells.Add(p.OwnKey == d.Key ? null : Separate(p.OwnKey, p.Program));
            table.AddRow(cells);
        }
        return Ui.Panel("Programs", null, null, table.Build(), rise);
    }

    private HyperlinkButton Separate(string own, string program)
    {
        var link = Ui.Link("Separate", async () =>
        {
            try
            {
                var dataDir = ctx.State.DataDir!;
                var refused = await Task.Run(() =>
                {
                    AppSetting was;
                    using (var conn = HealthDb.OpenRead(ctx.State.DatabasePath!)) was = AppSettings.Read(conn).GetValueOrDefault(own) ?? new();
                    return AppSettings.Save(dataDir, AppPaths.AllowSystemDrive, own, was with { MergedInto = null });
                });
                if (refused is not null) await Shell.ShowMessage(ctx.Window, "Not separated", refused);
                ctx.Redraw();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
            {
                await Shell.ShowMessage(ctx.Window, "Not separated", ex.Message);
            }
        }, OnyxTheme.AccentBrightBrush);
        AutomationProperties.SetName(link, $"Separate {program}");
        return link;
    }
}
