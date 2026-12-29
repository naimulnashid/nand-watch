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
/// Every drive: its life used, its health, its pace and its free space. The
/// two life figures (written against the rating, and the drive's own) stand
/// side by side and are never blended.
/// </summary>
public sealed class OverviewPage(PageContext ctx) : IPage
{
    private IReadOnlyList<DriveSummary> _drives = [];
    private DateTimeOffset? _lastReading;
    private bool _rstInstalled;
    private bool _scheduled = true;
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    public void Load()
    {
        _now = DateTimeOffset.UtcNow;
        using var conn = HealthDb.OpenRead(ctx.State.DatabasePath!);
        _drives = Summaries(conn, _now);
        _rstInstalled = CollectorTask.Query(CollectorTask.RstReaderName) is { Exists: true };
        // Null when Task Scheduler could not be asked: then the usual hour stands.
        _scheduled = CollectorTask.Query() is not ({ Exists: false } or { Enabled: false });
        _lastReading = _drives.Select(d => d.Latest?.At).Max();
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
        _lastReading = _now;
    }

    public UIElement Build()
    {
        var page = new StackPanel();
        var sub = _lastReading is { } last
            ? $"Last reading {Format.When(last, _now, TimeZoneInfo.Local)} · {(_scheduled ? $"the next at {NextRun(_now):HH:mm}" : "hourly readings are off")}"
            : null;
        page.Children.Add(Parts.PageHead("Drives", sub));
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

    /// <summary>A drive: its name and way in, then its cards, straight on the page (a card in a card says nothing twice).</summary>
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

        if (latest is { HasHealth: true } && d.Life is { } life)
        {
            body.Children.Add(Parts.Grid(220,
                DriveCards.Life(life, delay),
                DriveCards.Estimate(latest, delay + 40),
                Parts.FigureCard(LineIcon.Spare, "Spare blocks",
                    Parts.NumberValue(latest.AvailableSpare ?? 0, v => Math.Round(v).ToString("N0"), "%",
                        latest.AvailableSpare <= latest.SpareThreshold ? OnyxTheme.DangerBrush : null),
                    $"The drive warns at {latest.SpareThreshold}%", delay + 80),
                DriveCards.Pace(life, d.HistoryDays, delay + 120)));

            body.Children.Add(Parts.Grid(220,
                DriveCards.Temperature(latest, delay + 160),
                Parts.FigureCard(LineIcon.PowerOn, "Power-on time", Parts.CountValue(latest.PowerOnHours ?? 0, "h"),
                    latest.PowerCycles is { } cycles ? $"Over {Format.Count(cycles)} power cycles" : null, delay + 200),
                Parts.FigureCard(LineIcon.UnsafeShutdowns, "Unsafe shutdowns", Parts.CountValue(latest.UnsafeShutdowns ?? 0),
                    null, delay + 240, "Times the drive lost power without being told first, over its whole life."),
                Parts.FigureCard(LineIcon.MediaErrors, "Media errors", Parts.CountValue(latest.MediaErrors ?? 0, null, latest.MediaErrors > 0 ? OnyxTheme.DangerBrush : null),
                    latest.MediaErrors > 0 ? "Back up now" : null, delay + 280, "Data the drive could not read back, over its whole life.")));
        }
        else
        {
            body.Children.Add(Ui.Card(Parts.Note(d.HealthRefused is null
                ? "No health log has been read from this drive yet. Temperature, free space and its error log are recorded every hour."
                : _rstInstalled
                    ? "Intel RST does not pass this drive's health log on to a standard account. The RST reader is installed and reads it once a day; its first read has not landed yet (Sync now fetches it). Temperature, free space and the error log are recorded every hour."
                    : "Intel RST does not pass this drive's health log on to a standard account, so its wear, data written and spare are not recorded yet. Temperature, free space and the error log are recorded every hour. scripts\\Install.ps1 -RstReader adds a daily read through Intel RST (one administrator approval)."), new Thickness(25.6)));
            body.Children.Add(Parts.Grid(220,
                DriveCards.Temperature(latest, delay),
                Parts.FigureCard(LineIcon.ErrorLog, "Error log",
                    d.ErrorLog is { Value: > 0 } log ? Parts.CountValue(log.Value) : Parts.TextValue("Empty"),
                    d.ErrorLog is { Value: > 0 } l2 ? $"The newest entry's number, unchanged since {Format.When(l2.Since, _now, TimeZoneInfo.Local)}. Rejected requests from software add to it; it is not wear." : null,
                    delay + 40)));
        }

        var section = new StackPanel { Margin = new Thickness(0, 0, 0, 44) };
        section.Children.Add(DriveHead(d, subtitle));
        section.Children.Add(body);
        return section;
    }

    /// <summary>The drive's name with its status, what it is, and the way into its history.</summary>
    private Grid DriveHead(DriveSummary d, string subtitle)
    {
        var chip = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(OnyxMetrics.RadiusSm),
            Background = Ui.OnPage(OnyxTheme.AccentDimBrush),
            VerticalAlignment = VerticalAlignment.Center,
            Child = LineIcon.Of(LineIcon.Drive, OnyxTheme.AccentBrightBrush, 22, 1.75),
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

        // The way into a drive's history is its one action, so it is the accent button, not a link.
        var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        words.Children.Add(LineIcon.Of(LineIcon.Chart, OnyxTheme.AccentBrightBrush));
        words.Children.Add(Ui.Text("Charts and history", TextStyle.Small, 570, OnyxTheme.AccentBrightBrush, selectable: false));
        var open = Ui.Button(words, primary: true, onPage: true);
        open.VerticalAlignment = VerticalAlignment.Center;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(open, $"Charts and history, {d.Drive.Title}");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(open, $"charts-{d.Drive.Id}");
        open.Click += (_, _) => Open(d.Drive.Id);

        var head = new Grid { ColumnSpacing = 14, Margin = new Thickness(0, 0, 0, 18.4) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(chip);
        Grid.SetColumn(titles, 1);
        head.Children.Add(titles);
        Grid.SetColumn(open, 2);
        head.Children.Add(open);
        return head;
    }

    private void Open(long drive) => ctx.Navigate(new Route(PageKind.Drive, drive));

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
        var ring = new UsageRing(1 - free, low ? OnyxTheme.WarningBrush : OnyxTheme.AccentBrush, low ? OnyxTheme.WarningDimBrush : OnyxTheme.AccentDimBrush, centre);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
        var letter = Ui.Link(Ui.Text(v.Letter, TextStyle.H2, 650, spacing: -0.02, selectable: false), () => Open(drive.Id));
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
        card.Tapped += (_, _) => Open(drive.Id);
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
