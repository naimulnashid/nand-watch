using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using NandWatch.App.Charting;
using NandWatch.App.Controls;
using NandWatch.App.State;
using NandWatch.App.Theme;
using NandWatch.Core.Apps;
using NandWatch.Core.Data;
using NandWatch.Core.Naming;
using NandWatch.Core.Query;
using NandWatch.Core.View;
using NandWatch.Windows.Collect;
using Column = NandWatch.App.Controls.Column;

namespace NandWatch.App.Views;

/// <param name="First">The first day recorded; null when no app has been.</param>
/// <param name="Installed">Whether the app tracer's task is there, for what to say when nothing is recorded.</param>
/// <param name="Book">The chosen drive and range.</param>
public sealed record AppsData(IReadOnlyList<(long? Id, string Label)> Drives, AppBook Book, DateOnly? First,
    IReadOnlyDictionary<string, string> Colors, IReadOnlyDictionary<string, AppIcon> Logos, bool Installed)
{
    public IReadOnlyList<AppUse> Apps { get; } = Book.Uses();
}

/// <summary>What Apps is set to show. Days 0 is all of them.</summary>
public sealed class AppsFilter
{
    public long? Drive { get; set; }
    public int Days { get; set; }
    public bool Reads { get; set; }
    public string Query { get; set; } = "";
    public int Page { get; set; } = 1;
    public Sort Sort { get; set; } = new("written", true);
    public bool ShowHidden { get; set; }
}

/// <summary>
/// Which apps write to and read from the drives, from the optional app
/// tracer: the ten that did most, then all of them. Data Usage's By App, for
/// disks. Its bytes are what reached the drive, as the drive counts them,
/// not what a program asked for.
/// </summary>
public sealed class AppsPage(PageContext ctx) : IPage
{
    private readonly AppsFilter _f = ctx.AppsFilter;
    private AppsData? _d;
    private TextBox? _search;
    private bool _grid = UiSettings.Load().AppsView == "grid";

    public void Load()
    {
        using var conn = HealthDb.OpenRead(ctx.State.DatabasePath!);
        var today = DateOnly.FromDateTime(DateTime.Now);
        var first = AppHistory.First(conn);
        var traced = AppHistory.Drives(conn);
        var drives = HealthQueries.Drives(conn).Where(d => traced.Contains(d.Id))
            .Select(d => (Id: (long?)d.Id, Label: DriveLabel(conn, d)))
            .OrderBy(d => d.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (drives.Count != 1) drives.Insert(0, (null, "All drives"));
        if (drives.All(d => d.Id != _f.Drive)) _f.Drive = drives[0].Id;
        // Read once: a range or a drive is a part of it, and colours go by rank over everything, so an app keeps its own whatever is chosen.
        var all = AppHistory.Read(conn);
        var from = _f.Days == 0 ? "" : today.AddDays(1 - _f.Days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        _d = new AppsData(drives, all.Where(r => (_f.Drive is null || r.DriveId == _f.Drive) && string.CompareOrdinal(r.Date, from) >= 0), first,
            all.Colors(), Logos(ctx, all), CollectorTask.Query(CollectorTask.AppTracerName) is { Exists: true });
    }

    /// <summary>Every app's logo by the name shown; one renamed keeps its first name's.</summary>
    public static IReadOnlyDictionary<string, AppIcon> Logos(PageContext ctx, AppBook book) =>
        AppIcons.Map(AppDialog.LogoFolder(ctx), book.Apps.Values.Select(a => (a.Name, a.BaseName)));

    /// <summary>A drive as its letters and name.</summary>
    public static string DriveLabel(Microsoft.Data.Sqlite.SqliteConnection conn, DriveRow d) =>
        string.Join(" ", HealthQueries.LatestVolumes(conn, d.Id).Select(v => v.Letter).Append(d.Title));

    public void Placeholder() => _d = Views.Placeholder.Apps();

    public UIElement Build()
    {
        var d = _d!;
        if (d.First is not { } first)
            return d.Installed
                ? Parts.Empty("No apps recorded yet", "The app tracer is installed. Its first totals arrive with the next reading.")
                : Parts.Empty("Apps are not recorded",
                    "NAND Watch can keep what each app writes to and reads from each drive. It needs a small tracer that runs all the time as administrator, installed once with your approval. Its history starts that day. In the folder you installed from, run:",
                    code: @".\Install.ps1 -AppTracer");

        var page = new StackPanel();
        Action? list = null;
        page.Children.Add(Filters(d, () => list?.Invoke()));
        if (d.Apps.Count == 0)
        {
            page.Children.Add(Ui.Panel("Apps", null, null, Parts.Note($"No app used {Chosen(d)} in this range. Apps are recorded since {Format.Date(first)}.")));
            return page;
        }
        // One switch stands on both cards: they are the same bytes, by app and by day.
        page.Children.Add(OnyxRedrawable.Of((redraw, rise) =>
        {
            var charts = new StackPanel();
            charts.Children.Add(Top(d, redraw, rise));
            if (Daily(d, redraw, rise) is { } daily) charts.Children.Add(daily);
            return charts;
        }));
        page.Children.Add(OnyxRedrawable.Of((redraw, rise) =>
        {
            list = redraw;
            return All(d, first, redraw, rise);
        }));
        return page;
    }

    private string Chosen(AppsData d) => _f.Drive is null ? "a drive" : d.Drives.First(x => x.Id == _f.Drive).Label;

    /// <summary>Search, drive and range in one row over the page, which all of it follows.</summary>
    private Grid Filters(AppsData d, Action redrawList)
    {
        var row = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 0, 0, 18.4) };
        void Put(FrameworkElement e, GridLength width)
        {
            Grid.SetColumn(e, row.ColumnDefinitions.Count);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            e.VerticalAlignment = VerticalAlignment.Stretch;
            row.Children.Add(e);
        }
        var search = Ui.Field("Search apps", _f.Query, "Search apps");
        // On the page, not on a card: the inset shade it has there would sink into the light canvas.
        foreach (var state in new[] { "", "PointerOver", "Focused" }) search.Resources[$"TextControlBackground{state}"] = OnyxTheme.SurfaceBrush;
        search.Background = OnyxTheme.SurfaceBrush;
        search.TextChanged += (_, _) =>
        {
            if (search.Text == _f.Query) return;
            _f.Query = search.Text;
            _f.Page = 1;
            redrawList();
        };
        Ui.SetTip(search, "Press / or Ctrl+F");
        _search = search;
        Put(search, new GridLength(1, GridUnitType.Star));
        if (d.Drives.Count > 1)
            Put(new OnyxPicker("Drive", [.. d.Drives.Select(x => x.Label)], d.Drives.ToList().FindIndex(x => x.Id == _f.Drive), i =>
            {
                _f.Drive = d.Drives[i].Id;
                _f.Page = 1;
                ctx.Redraw();
            }), GridLength.Auto);
        Put(RangePicker.Create("Range", [1, 7, 30, 90, 0], _f.Days, days =>
        {
            _f.Days = days;
            _f.Page = 1;
            ctx.Redraw();
        }), GridLength.Auto);
        var clear = Ui.Button(new FontIcon { Glyph = "\uE711", FontSize = 14 }, padding: new Thickness(12, 0, 12, 0), onPage: true);
        AutomationProperties.SetName(clear, "Clear filters");
        Ui.SetTip(clear, "Clear the search, drive and range");
        clear.Click += (_, _) =>
        {
            (_f.Query, _f.Drive, _f.Days, _f.Page) = ("", d.Drives[0].Id, 0, 1);
            ctx.Redraw();
        };
        Put(clear, GridLength.Auto);
        return row;
    }

    public bool FocusSearch()
    {
        if (_search is not { IsLoaded: true } box) return false;
        box.Focus(FocusState.Keyboard);
        box.SelectAll();
        return true;
    }

    /// <summary>Written or read, one at a time as on a drive's page: on one axis the reads flatten the writes, which are what wear it.</summary>
    public static Border Measure(bool reads, Action<bool> set) => OnyxSwitch.Of(
        [("written", "Written", "\uE70F", "Show bytes written"), ("read", "Read", "\uE736", "Show bytes read")],
        reads ? "read" : "written", key => set(key == "read"));

    private Border Measure(Action redraw) => Measure(_f.Reads, reads =>
    {
        _f.Reads = reads;
        redraw();
    });

    private void Open(string key) => ctx.Navigate(new Route(PageKind.App, App: key));

    /// <summary>Each day's bytes, a band for each of the apps that did most over the range. Null for a range of one day.</summary>
    private Border? Daily(AppsData d, Action redraw, bool rise)
    {
        if (d.Book.Rows.Select(r => r.Date).Distinct().Count() < 2) return null;
        var (series, days) = Charts.StackDays(d.Book.Rows.GroupBy(r => r.Key).Select(g =>
        {
            var name = d.Book.Apps[g.Key].Name;
            return new StackThing(g.Key, name, [.. g.GroupBy(r => r.Date).Select(x => (x.Key, (double)x.Sum(r => _f.Reads ? r.Read : r.Written)))], AppInk.Hex(AppInk.Of(d.Colors, name)));
        }));
        if (days.Count == 0) return null;
        var chart = new StackedChart(series, days, Format.BytesText, iso => Format.DayLong(Heatmap.Parse(iso)), Axes.ByteTick, iso => Format.DayShort(Heatmap.Parse(iso)));
        var body = new StackPanel();
        body.Children.Add(chart);
        body.Children.Add(chart.Legend());
        return Ui.Panel("Daily by app", null, Measure(redraw), body, rise);
    }

    private long Of(AppUse a) => _f.Reads ? a.Read : a.Written;

    /// <summary>The ten that did most. A bar opens its app's page, as its name in the list does.</summary>
    private Border Top(AppsData d, Action redraw, bool rise)
    {
        var top = d.Apps.Where(a => Of(a) > 0 && !a.Hidden).OrderByDescending(Of).Take(10)
            .Select(a => new RankBar(a.Key, a.Name, Of(a), AppInk.Hex(AppInk.Of(d.Colors, a.Name)), HasPage: true)).ToList();
        return Ui.Panel("Top 10", null, Measure(redraw), top.Count == 0
            ? Parts.Note($"Nothing {(_f.Reads ? "read" : "written")} in this range.")
            : new RankChart(top, Format.BytesText, Axes.ByteTick, labelWidth: 215, whole: "these ten", open: b => Open(b.Id)), rise);
    }

    private Border All(AppsData d, DateOnly first, Action redraw, bool rise)
    {
        var sub = $"{d.Apps.Count} {(d.Apps.Count == 1 ? "app" : "apps")} · {Format.BytesText(d.Apps.Sum(a => a.Written))} written · {Format.BytesText(d.Apps.Sum(a => a.Read))} read"
            + (_f.Days == 0 ? $" since {Format.Date(first)}" : "");
        var words = _f.Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // A search looks through the hidden ones too: someone typing a name knows which app they want.
        var hidden = d.Apps.Count(a => a.Hidden);
        var found = d.Apps.Where(a => (words.Length > 0 || _f.ShowHidden || !a.Hidden) && words.All(w => a.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
        if (found.Count == 0) return Ui.Panel("Apps", sub, View(redraw), Parts.Note($"No app matches \u201c{_f.Query.Trim()}\u201d."), rise);

        var rows = Tables.Rows(found, a => _f.Sort.Key switch
        {
            "app" => a.Name,
            "read" => a.Read,
            "days" => a.Days,
            _ => a.Written,
        }, _f.Sort.Desc);
        _f.Page = Pages.Clamp(_f.Page, Pages.Count(rows.Count));
        var shown = rows.Skip((_f.Page - 1) * Pages.PageSize).Take(Pages.PageSize).ToList();
        var paged = rows.Count > Pages.PageSize;
        var list = _grid ? Cards(d, shown, rise) : Table(d, shown, paged, redraw);
        var body = new StackPanel { Spacing = _grid ? 18.4 : 0 };
        body.Children.Add(list);
        if (paged) body.Children.Add(Turn(rows.Count, redraw));
        if (hidden > 0 && words.Length == 0)
        {
            var show = Ui.Chip(_f.ShowHidden ? $"Leave out the {hidden} hidden" : $"Show {hidden} hidden", _f.ShowHidden);
            AutomationProperties.SetAutomationId(show, "apps-hidden");
            show.HorizontalAlignment = HorizontalAlignment.Left;
            show.Margin = new Thickness(0, _grid ? 0 : 18, 0, 0);
            show.Click += (_, _) =>
            {
                _f.ShowHidden = !_f.ShowHidden;
                redraw();
            };
            body.Children.Add(show);
        }
        return Ui.Panel("Apps", sub, View(redraw), body, rise);
    }

    private Pager Turn(int count, Action redraw)
    {
        var pager = new Pager(_f.Page, count, "apps");
        pager.PageChanged += to =>
        {
            _f.Page = to;
            redraw();
        };
        return pager;
    }

    // The table's columns, in its order: what either view can be sorted by.
    private static readonly (string Key, string Label)[] Sorts = [("app", "App"), ("written", "Written"), ("read", "Read"), ("days", "Days")];

    /// <summary>Table or grid, remembered. The grid has no headers to press, so what they do stands beside the switch; both views share the one order.</summary>
    private StackPanel View(Action redraw)
    {
        void To(Sort sort)
        {
            _f.Sort = sort;
            _f.Page = 1;
            redraw();
        }
        OnyxPicker? by = null;
        Button? turn = null;
        if (_grid)
        {
            by = new OnyxPicker("Sort by", [.. Sorts.Select(s => s.Label)], Array.FindIndex(Sorts, s => s.Key == _f.Sort.Key), i => To(new Sort(Sorts[i].Key, Sorts[i].Key != "app")));
            Ui.SetTip(by, "Sort by");
            var says = (_f.Sort.Key == "app", _f.Sort.Desc) switch
            {
                (true, false) => "A to Z",
                (true, true) => "Z to A",
                (false, false) => "Smallest first",
                _ => "Largest first",
            };
            turn = Ui.Button(Ui.Text(_f.Sort.Mark, TextStyle.Small, 600, selectable: false), padding: new Thickness(12, 7, 12, 7));
            AutomationProperties.SetAutomationId(turn, "apps-order");
            AutomationProperties.SetName(turn, $"Order: {says}");
            Ui.SetTip(turn, says);
            turn.Click += (_, _) => To(_f.Sort with { Desc = !_f.Sort.Desc });
        }
        var view = OnyxSwitch.Of([("table", "Table", "\uE8FD", "Show apps as a table"), ("grid", "Grid", "\uF0E2", "Show apps as a grid")], _grid ? "grid" : "table", key =>
        {
            _grid = key == "grid";
            UiSettings.Change(s => s.AppsView = key);
            redraw();
        });
        return OnyxSwitch.Aside(by, turn, view);
    }

    private UIElement Table(AppsData d, IReadOnlyList<AppUse> apps, bool abovePager, Action redraw)
    {
        Column Head(string header, string key, bool numeric = true, int hide = 0) => Column.Sorted(header, key, _f.Sort, to =>
        {
            _f.Sort = to;
            _f.Page = 1;
            redraw();
        }, numeric, hide: hide);
        var table = new DataTable([Head("App", "app", numeric: false), Head("Written", "written"), Head("Read", "read"), Head("Days", "days", hide: 1)]) { RowPadding = 11 };
        foreach (var a in apps)
            table.AddRow([Name(d, a), DataTable.Cell(Format.BytesText(a.Written)), DataTable.Cell(Format.BytesText(a.Read)),
                DataTable.Cell(Format.Count(a.Days), OnyxTheme.TextFaintBrush)]);
        return abovePager ? table.BuildAbovePager() : table.Build();
    }

    private FitGrid Cards(AppsData d, IReadOnlyList<AppUse> apps, bool rise)
    {
        var grid = Parts.Grid(205);
        for (var i = 0; i < apps.Count; i++)
        {
            var card = Card(d, apps[i]);
            grid.Children.Add(card);
            if (rise) Ui.Rise(card, Math.Min(i * 22, 360));
        }
        return grid;
    }

    /// <summary>Data Usage's grid card: the mark, the name, the figure the list is sorted by, then the other.</summary>
    private Border Card(AppsData d, AppUse a)
    {
        var stack = new StackPanel();
        var mark = AppIconView.Create(a.Name, AppInk.Of(d.Colors, a.Name), d.Logos.GetValueOrDefault(a.Name), a.Path, 48);
        mark.HorizontalAlignment = HorizontalAlignment.Left;
        mark.Margin = new Thickness(0, 0, 0, 13);
        stack.Children.Add(mark);
        stack.Children.Add(Title(a, 600));
        stack.Opacity = a.Hidden ? 0.6 : 1;
        var reads = _f.Sort.Key == "read";
        var (first, second) = reads ? (a.Read, a.Written) : (a.Written, a.Read);
        var figure = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Margin = new Thickness(0, 11, 0, 0) };
        figure.Children.Add(Ui.Text(Format.BytesText(first), TextStyle.H2, 650, OnyxTheme.TextBrush, -0.02, numeric: true));
        var verb = Ui.Text(reads ? "read" : "written", TextStyle.Small, 400, OnyxTheme.TextDimBrush);
        verb.VerticalAlignment = VerticalAlignment.Bottom;
        verb.Margin = new Thickness(0, 0, 0, 2);
        figure.Children.Add(verb);
        stack.Children.Add(figure);
        var other = Ui.Text($"{Format.BytesText(second)} {(reads ? "written" : "read")}", TextStyle.Small, 400, OnyxTheme.TextDimBrush, numeric: true);
        other.Margin = new Thickness(0, 4, 0, 6);
        stack.Children.Add(other);
        stack.Children.Add(Ui.Text($"{Format.Count(a.Days)} {(a.Days == 1 ? "day" : "days")}", TextStyle.Caption, 400, OnyxTheme.TextFaintBrush, numeric: true));

        var card = new Border
        {
            Background = OnyxTheme.SurfaceInsetBrush,
            BorderBrush = OnyxTheme.BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(OnyxMetrics.RadiusSm),
            Padding = new Thickness(18, 17, 18, 16),
            Child = stack,
        };
        // Its ground is the inset shade, which a skeleton would take for content.
        Skeleton.Card(card);
        Ui.HoverLift(card, 3);
        // The whole card opens it for the mouse; its name is the link for the keyboard.
        OnyxCursor.Hand(card);
        card.Tapped += (_, _) => Open(a.Key);
        return card;
    }

    /// <summary>The app's name, a link to its page, cut short with the whole of it on hover; "Windows" says what it stands for.</summary>
    private HyperlinkButton Title(AppUse a, int weight)
    {
        var words = Ui.Text(a.Name, TextStyle.Body, weight, OnyxTheme.TextBrush, selectable: false);
        words.TextTrimming = TextTrimming.CharacterEllipsis;
        var name = Ui.Link(words, () => Open(a.Key));
        name.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(name, a.Name);
        if (a.Key == AppIdentity.Windows) Ui.SetTip(name, WhatWindowsIs);
        else words.IsTextTrimmedChanged += (_, _) => Ui.SetTip(name, a.Name);
        return name;
    }

    public const string WhatWindowsIs = "The file system's own records, the registry, shadow copies, the page file, and anything no app could be named for";

    private Grid Name(AppsData d, AppUse a)
    {
        var cell = new Grid { ColumnSpacing = 11 };
        cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cell.Children.Add(AppIconView.Create(a.Name, AppInk.Of(d.Colors, a.Name), d.Logos.GetValueOrDefault(a.Name), a.Path));
        var name = Title(a, 500);
        if (a.Hidden) cell.Opacity = 0.6;
        Grid.SetColumn(name, 1);
        cell.Children.Add(name);
        return cell;
    }
}
