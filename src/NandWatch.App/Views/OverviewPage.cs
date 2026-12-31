using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NandWatch.App.Charting;
using NandWatch.App.Controls;
using NandWatch.App.Theme;
using NandWatch.Core.Data;
using NandWatch.Core.Query;
using NandWatch.Core.View;
using NandWatch.Windows.Collect;
using Projection = NandWatch.Core.Query.Projection;

namespace NandWatch.App.Views;

/// <summary>One drive as the overview draws it.</summary>
public sealed record DriveSummary(
    DriveRow Drive,
    LatestReading? Latest,
    LifeEstimate? Life,
    IReadOnlyList<VolumeRow> Volumes,
    (DateTimeOffset Since, long Value)? ErrorLog,
    RefusalRow? HealthRefused,
    int HistoryDays);

/// <summary>
/// All the drives together: for each its life used, its pace, its temperature
/// and what it writes a day, then every volume's free space. The two life
/// figures (written against the rating, and the drive's own) stand side by
/// side and are never blended. One drive chosen in the sidebar has
/// <see cref="DrivePage"/> in this page's place, and every figure here leads there.
/// </summary>
public sealed class OverviewPage(PageContext ctx) : IPage
{
    private IReadOnlyList<DriveSummary> _drives = [];
    private IReadOnlyDictionary<long, IReadOnlyList<DayWrites>> _days = new Dictionary<long, IReadOnlyList<DayWrites>>();
    private bool _rstInstalled;
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    public void Load()
    {
        _now = DateTimeOffset.UtcNow;
        using var conn = HealthDb.OpenRead(ctx.State.DatabasePath!);
        _drives = Summaries(conn, _now);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_now, TimeZoneInfo.Local).DateTime);
        _days = _drives.ToDictionary(d => d.Drive.Id, d =>
        {
            var written = HealthQueries.Written(conn, d.Drive.Id);
            return written.Count == 0 ? [] : WriteHistory.Daily(written, written[0].LocalDate, today, HealthQueries.HealthInterval(conn, d.Drive.Id)).Days;
        });
        _rstInstalled = CollectorTask.Query(CollectorTask.RstReaderName) is { Exists: true };
    }

    /// <summary>Every drive as the Overview (and the tray's tooltip) sees it, in display order.</summary>
    public static IReadOnlyList<DriveSummary> Summaries(Microsoft.Data.Sqlite.SqliteConnection conn, DateTimeOffset now)
    {
        var zone = TimeZoneInfo.Local;
        var refusals = HealthQueries.Refusals(conn);
        var list = new List<DriveSummary>();
        foreach (var drive in HealthQueries.Drives(conn))
        {
            var latest = HealthQueries.Latest(conn, drive.Id);
            var written = HealthQueries.Written(conn, drive.Id);
            var life = latest is { HasHealth: true } ? Projection.Estimate(written, latest.PercentageUsed, drive.RatedTbw, now, zone) : null;
            var days = written.Count == 0 ? 0 : (int)(written[^1].At - written[0].At).TotalDays;
            list.Add(new DriveSummary(drive, latest, life, HealthQueries.LatestVolumes(conn, drive.Id), HealthQueries.ErrorLogSince(conn, drive.Id),
                refusals.FirstOrDefault(r => r.Model == drive.Model && r.Request == Collector.HealthRequest), days));
        }
        return Order(list);
    }

    public void Placeholder()
    {
        _now = DateTimeOffset.UtcNow;
        _drives = Views.Placeholder.Drives(_now);
        _days = _drives.Where(d => d.Life is not null).ToDictionary(d => d.Drive.Id, _ => Views.Placeholder.Drive(_now).Writes);
    }

    public UIElement Build()
    {
        var page = new StackPanel();
        var delay = 0;
        foreach (var d in _drives) page.Children.Add(DriveSection(d, delay += 60));
        if (_drives.Any(d => d.Volumes.Count > 0)) page.Children.Add(FreeSpace(_drives, delay + 60));
        return page;
    }

    /// <summary>
    /// Drives needing attention first (red, then amber), then by drive letter,
    /// so the drive at risk is never below the fold behind a healthy one.
    /// Windows' disk numbers decide nothing.
    /// </summary>
    public static IReadOnlyList<DriveSummary> Order(IEnumerable<DriveSummary> drives) => drives
        .OrderBy(d => Severity(d) switch { Ui.BadgeKind.Bad => 0, Ui.BadgeKind.Caution => 1, _ => 2 })
        .ThenBy(d => d.Volumes.Count > 0 ? d.Volumes.Min(v => v.Letter) : "~")
        .ToList();

    /// <summary>The scheduled task's next hourly run, at seven past.</summary>
    public static DateTime NextRun(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Local).DateTime;
        var next = local.Date.AddHours(local.Hour).AddMinutes(7);
        return next > local ? next : next.AddHours(1);
    }

    /// <summary>A drive: its name, then its cards and its days, straight on the page (a card in a card says nothing twice).</summary>
    private StackPanel DriveSection(DriveSummary d, int delay)
    {
        var letters = string.Join(" ", d.Volumes.Select(v => v.Letter));
        // The model as Windows reports it, when the title is a readable name or a label.
        var model = d.Drive.Title == d.Drive.Model.Trim() ? "" : d.Drive.Model.Trim();
        // A health log from the RST reader is daily: say so, and how old it is.
        var source = d.Latest is { HealthSource: "rst", HealthAt: { } at } ? $"health log through Intel RST, {Format.When(at, _now, TimeZoneInfo.Local)}" : "";
        var subtitle = string.Join(" · ", new[] { letters, model, $"firmware {d.Drive.Firmware}", source }.Where(s => s.Length > 0));
        var body = new StackPanel { Spacing = 18.4 };
        var latest = d.Latest;
        var id = d.Drive.Id;
        Border To(Border card, string section, string what) => Parts.Linked(card, $"{what}, {d.Drive.Title}", () => ctx.OpenDrive(id, section));

        if (DriveCards.Trouble(latest) is { } trouble)
        {
            trouble.Margin = new Thickness(0); // the body has the gaps
            body.Children.Add(trouble);
        }
        if (latest is { HasHealth: true } && d.Life is { } life)
        {
            body.Children.Add(Parts.Grid(250,
                To(DriveCards.Life(life, delay), DrivePage.Life, "Life chart"),
                To(DriveCards.Estimate(latest, delay + 40), DrivePage.Life, "Life chart"),
                To(DriveCards.Pace(life, d.HistoryDays, delay + 80), DrivePage.Life, "Life chart"),
                To(DriveCards.Temperature(latest, delay + 120), DrivePage.Temperature, "Temperature chart")));
            var days = _days.GetValueOrDefault(id) ?? [];
            // A line needs a second day.
            if (days.Count > 1)
            {
                var chart = Ui.Panel("Written per day", null, null, new TrendChart(
                    DailyBytes.Points(days), Format.BytesText, iso => Format.DayLong(Heatmap.Parse(iso)),
                    Axes.ByteTick, iso => Format.DayShort(Heatmap.Parse(iso)), height: 190));
                chart.Margin = new Thickness(0);
                body.Children.Add(To(chart, DrivePage.PerDay, "Written per day"));
            }
        }
        else
        {
            body.Children.Add(Ui.Card(Parts.Note(DriveCards.NoHealth(d.HealthRefused, _rstInstalled)), new Thickness(25.6)));
            body.Children.Add(Parts.Grid(250, To(DriveCards.Temperature(latest, delay), DrivePage.Temperature, "Temperature chart"), DriveCards.ErrorLog(d.ErrorLog, _now, delay + 40)));
        }

        var section = new StackPanel { Margin = new Thickness(0, 0, 0, 44) };
        section.Children.Add(DriveHead(d, subtitle));
        section.Children.Add(body);
        return section;
    }

    /// <summary>The drive's name, which chooses it, with its status and what it is.</summary>
    private Grid DriveHead(DriveSummary d, string subtitle)
    {
        var chip = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(OnyxMetrics.RadiusSm),
            Background = Ui.OnPage(OnyxTheme.AccentDimBrush),
            VerticalAlignment = VerticalAlignment.Center,
            Child = LineIcon.Of(LineIcon.MemoryStick, OnyxTheme.AccentBrightBrush, 22, 1.75),
        };

        var name = Ui.Text(d.Drive.Title, TextStyle.H2, 600, spacing: -0.02, selectable: false);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.IsTextTrimmedChanged += (t, _) => Ui.SetTip(t, d.Drive.Title);
        var link = Ui.Link(name, () => Open(d.Drive.Id));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(link, d.Drive.Title);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(link, $"drive-{d.Drive.Id}");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHeadingLevel(link, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        var badge = Status(d, onPage: true);
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        title.Children.Add(link);
        title.Children.Add(badge);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        // The name gives way, never the status.
        titles.SizeChanged += (_, e) => name.MaxWidth = Math.Max(80, e.NewSize.Width - badge.ActualWidth - title.Spacing);
        titles.Children.Add(title);
        if (subtitle.Length > 0) titles.Children.Add(Ui.Text(subtitle, TextStyle.Small, 400, OnyxTheme.TextDimBrush, wrap: true));

        var head = new Grid { ColumnSpacing = 14, Margin = new Thickness(0, 0, 0, 18.4) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(chip);
        Grid.SetColumn(titles, 1);
        head.Children.Add(titles);
        return head;
    }

    private void Open(long drive, string? section = null) => ctx.OpenDrive(drive, section);

    /// <summary>Every volume's free space as a ring, side by side, in the drives' order.</summary>
    private StackPanel FreeSpace(IReadOnlyList<DriveSummary> drives, int delay)
    {
        var cards = drives.SelectMany(d => d.Volumes.Select(v => VolumeCard(v, d.Drive, delay += 40))).ToArray();
        var title = Ui.Text("Free space", TextStyle.H2, 600, spacing: -0.02);
        title.Margin = new Thickness(0, 0, 0, 18.4);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        var section = new StackPanel();
        section.Children.Add(title);
        section.Children.Add(Parts.Grid(340, cards));
        return section;
    }

    /// <summary>A volume's ring. The whole card opens its drive; its letter is the same link, for the keyboard.</summary>
    private Border VolumeCard(VolumeRow v, DriveRow drive, int delay)
    {
        var free = v.TotalBytes > 0 ? (double)v.FreeBytes / v.TotalBytes : 0;
        // The ring is how full the volume is: more ink is more used. Amber below 10% free, whatever the size.
        var centre = new StackPanel { Spacing = 0 };
        var percent = Ui.Text(Format.Percent(free * 100), TextStyle.Stat, 650, free < DriveCards.Low ? OnyxTheme.WarningBrush : OnyxTheme.TextBrush, -0.035, numeric: true);
        // The stat style, shrunk to fit the hole, as Onyx's donut does: never larger than the style.
        percent.FontSize = Math.Min(OnyxText.Size(TextStyle.Stat), UsageRing.DefaultSize * 0.2);
        percent.HorizontalAlignment = HorizontalAlignment.Center;
        var word = Ui.Text("free", TextStyle.Caption, 500, OnyxTheme.TextDimBrush);
        word.HorizontalAlignment = HorizontalAlignment.Center;
        centre.Children.Add(percent);
        centre.Children.Add(word);
        var low = free < DriveCards.Low;
        var ring = new UsageRing(1 - free, low ? OnyxTheme.WarningBrush : OnyxTheme.AccentBrush, centre);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
        var letter = Ui.Link(Ui.Text(v.Letter, TextStyle.H2, 650, spacing: -0.02, selectable: false), () => Open(drive.Id, DrivePage.FreeSpace));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(letter, $"{v.Letter} {drive.Title}");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(letter, $"volume-{v.Letter}");
        // The card's own handler would open the page a second time.
        letter.Tapped += (_, e) => e.Handled = true;
        text.Children.Add(letter);
        text.Children.Add(Ui.Text(drive.Title, TextStyle.Small, 500, OnyxTheme.TextDimBrush, wrap: true));
        var bytes = Ui.Text($"{Format.BytesText(v.FreeBytes)} free of {Format.BytesText(v.TotalBytes)}", TextStyle.Small, 400, OnyxTheme.TextDimBrush, numeric: true);
        bytes.Margin = new Thickness(0, 6, 0, 0);
        text.Children.Add(bytes);

        var row = new Grid { ColumnSpacing = 24 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(ring);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var card = OnyxCursor.Hand(Ui.Card(row, new Thickness(22), hover: true));
        card.Tapped += (_, _) => Open(drive.Id, DrivePage.FreeSpace);
        Ui.Rise(card, delay);
        return card;
    }

    /// <summary>
    /// A word, not only a colour (Onyx). Red only when something broke:
    /// a warning bit, spare at its threshold, media errors.
    /// </summary>
    public static Border Status(DriveSummary d, bool onPage = false)
    {
        var (text, kind) = StatusOf(d);
        var badge = Ui.Badge(text, kind);
        if (onPage && badge.Background is SolidColorBrush { Color.A: > 0 } fill) badge.Background = Ui.OnPage(fill);
        return badge;
    }

    private static Ui.BadgeKind Severity(DriveSummary d) => StatusOf(d).Kind;

    public static (string Text, Ui.BadgeKind Kind) StatusOf(DriveSummary d)
    {
        var l = d.Latest;
        if (l is null) return ("No reading", Ui.BadgeKind.Plain);
        var hot = l.SensorTemperatureC is { } t && l.WarningTemperatureC is { } w && t >= w;
        if (!l.HasHealth) return hot ? ("Running hot", Ui.BadgeKind.Caution) : ("Partly readable", Ui.BadgeKind.Plain);
        if (l.CriticalWarning > 0 || l.AvailableSpare <= l.SpareThreshold || l.MediaErrors > 0) return ("Needs attention", Ui.BadgeKind.Bad);
        var worn = d.Life?.UsedByWritesPercent >= DriveCards.Worn || l.PercentageUsed >= DriveCards.Worn;
        if (worn || hot) return (worn ? "Wearing" : "Running hot", Ui.BadgeKind.Caution);
        return ("Healthy", Ui.BadgeKind.Ok);
    }
}
