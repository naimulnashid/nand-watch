using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NandWatch.App.Charting;
using NandWatch.App.Controls;
using NandWatch.App.Theme;
using NandWatch.Core.Data;
using NandWatch.Core.Nvme;
using NandWatch.Core.Query;
using NandWatch.Core.View;
using NandWatch.Windows.Collect;
using Projection = NandWatch.Core.Query.Projection;

namespace NandWatch.App.Views;

/// <summary>Everything one drive page draws, read in one go off the UI thread.</summary>
public sealed record DriveDetail(
    DriveSummary Summary,
    IReadOnlyList<TimePoint> Written,
    IReadOnlyList<DayWrites> Writes,
    IReadOnlyList<DayWrites> Reads,
    IReadOnlyList<TimePoint> Temperatures,
    IReadOnlyList<VolumeSeries> FreeSpace,
    IReadOnlyList<DayWrites> AllWrites,
    IReadOnlyList<DayWrites> AllReads);

/// <summary>
/// One drive over time: how far through its rating it is and when it gets
/// there, what it writes a day, its temperature and its free space. Each
/// chart has its own range, kept while the page is open. It is the Overview
/// with a drive chosen in the sidebar.
/// </summary>
public sealed class DrivePage(PageContext ctx, long driveId) : IPage
{
    /// <summary>The projection's axis stops this far ahead; a slower pace is said in words.</summary>
    private static readonly TimeSpan Horizon = TimeSpan.FromDays(15 * 365.25);

    private int _writeDays, _tempDays = 30, _spaceDays;   // 0 is all of the history
    private bool _showReads;   // opens on writes: they are what wears the drive
    private DriveDetail? _d;
    private DateTimeOffset _now = DateTimeOffset.UtcNow;
    private DateTimeOffset? _first;

    /// <summary>The page's parts a figure can lead to (<see cref="Section"/>).</summary>
    public const string Life = "life", PerDay = "per-day", Temperature = "temperature", FreeSpace = "free-space", Condition = "condition";

    private readonly Dictionary<string, FrameworkElement> _parts = [];
    private bool _rstInstalled;

    public FrameworkElement? Section(string name) => _parts.GetValueOrDefault(name);

    private T Part<T>(string name, T element) where T : FrameworkElement
    {
        _parts[name] = element;
        return element;
    }

    /// <summary>A figure's card, which scrolls to the chart of it below.</summary>
    private Border To(Border card, string part, string what) => Parts.Linked(card, what, () => _parts.GetValueOrDefault(part)?.StartBringIntoView(
        new BringIntoViewOptions { AnimationDesired = OnyxMotion.Enabled, VerticalAlignmentRatio = 0, VerticalOffset = -20 }));

    public void Load()
    {
        _now = DateTimeOffset.UtcNow;
        var zone = TimeZoneInfo.Local;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_now, zone).DateTime);
        using var conn = HealthDb.OpenRead(ctx.State.DatabasePath!);
        var drive = HealthQueries.Drives(conn).FirstOrDefault(x => x.Id == driveId)
            ?? throw new InvalidOperationException("That drive is not in the history.");
        var latest = HealthQueries.Latest(conn, drive.Id);
        var written = HealthQueries.Written(conn, drive.Id);
        var read = HealthQueries.Read(conn, drive.Id);
        var life = latest is { HasHealth: true } ? Projection.Estimate(written, latest.PercentageUsed, drive.RatedTbw, _now, zone) : null;
        var refused = HealthQueries.Refusals(conn).FirstOrDefault(r => r.Model == drive.Model && r.Request == Collector.HealthRequest);
        var historyDays = written.Count == 0 ? 0 : (int)(written[^1].At - written[0].At).TotalDays;
        var summary = new DriveSummary(drive, latest, life, HealthQueries.LatestVolumes(conn, drive.Id), HealthQueries.ErrorLogSince(conn, drive.Id), refused, historyDays);

        // The range starts no earlier than the first reading: days before it
        // are not "unknown", they are before this app existed.
        var first = written.Count > 0 ? written[0].LocalDate : today;
        var from = _writeDays == 0 || first > today.AddDays(1 - _writeDays) ? first : today.AddDays(1 - _writeDays);
        var since = (int days) => days == 0 ? DateTimeOffset.MinValue : _now.AddDays(-days);
        _first = HealthQueries.FirstReading(conn, drive.Id);
        _rstInstalled = CollectorTask.Query(CollectorTask.RstReaderName) is { Exists: true };

        _d = new DriveDetail(
            summary,
            // The cumulative line is one point a day. It is drawn unbroken: both
            // ends of any gap are measured, and the counter only climbs.
            Series.LastPerDay(written, p => p.LocalDate).Select(p => new TimePoint(p.At, (double)HealthLog.Terabytes((UInt128)p.Value))).ToList(),
            WriteHistory.Daily(written, from, today, HealthQueries.HealthInterval(conn, drive.Id)).Days,
            WriteHistory.Daily(read, from, today, HealthQueries.HealthInterval(conn, drive.Id)).Days,
            HealthQueries.Temperatures(conn, drive.Id, since(_tempDays)),
            HealthQueries.FreeSpace(conn, drive.Id, since(_spaceDays)),
            // The heat map is the whole history, whatever the charts above show.
            written.Count == 0 ? [] : WriteHistory.Daily(written, first, today, HealthQueries.HealthInterval(conn, drive.Id)).Days,
            written.Count == 0 ? [] : WriteHistory.Daily(read, first, today, HealthQueries.HealthInterval(conn, drive.Id)).Days);
    }

    public void Placeholder()
    {
        _now = DateTimeOffset.UtcNow;
        _first = null;
        _d = Views.Placeholder.Drive(_now);
    }

    public UIElement Build()
    {
        var d = _d!;
        var s = d.Summary;
        var page = new StackPanel();
        var letters = string.Join(" ", s.Volumes.Select(v => v.Letter));
        var model = s.Drive.Title == s.Drive.Model.Trim() ? "" : s.Drive.Model.Trim();
        var sub = string.Join(" · ", new[] { letters, model, $"firmware {s.Drive.Firmware}" }.Where(x => x.Length > 0));
        var status = OverviewPage.Status(s, onPage: true);
        var head = new Grid { ColumnSpacing = 16 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(Parts.PageHead(s.Drive.Title, sub, after: status));
        var edit = Ui.Button(LineIcon.Of(LineIcon.Pencil, OnyxTheme.TextBrush, 18), padding: new Thickness(10));
        edit.VerticalAlignment = VerticalAlignment.Bottom;
        edit.Margin = new Thickness(0, 0, 0, 35); // the head's own, so the two end on one line
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(edit, "Edit drive");
        Ui.SetTip(edit, "Edit the drive's name and rating");
        edit.Click += async (_, _) =>
        {
            if (await DriveDialog.Show(ctx, s.Drive)) ctx.Redraw();
        };
        Grid.SetColumn(edit, 1);
        head.Children.Add(edit);
        page.Children.Add(head);

        if (DriveCards.Trouble(s.Latest) is { } trouble) page.Children.Add(trouble);
        Border Temp(int delay) => To(DriveCards.Temperature(s.Latest, delay), Temperature, "Temperature chart");
        Border Space(int delay) => To(DriveCards.FreeSpace(s.Volumes, delay), FreeSpace, "Free space chart");
        var cards = s.Latest is { HasHealth: true } && s.Life is { } estimate
            ? Parts.Grid(250, To(DriveCards.Life(estimate, 0), Life, "Life chart"), To(DriveCards.Estimate(s.Latest, 40), Life, "Life chart"), To(DriveCards.Pace(estimate, s.HistoryDays, 80), Life, "Life chart"), Temp(120))
            : Parts.Grid(250, Temp(0), Space(40), DriveCards.ErrorLog(s.ErrorLog, _now, 80));
        cards.Margin = new Thickness(0, 0, 0, 18.4); // the gap a panel keeps below itself
        page.Children.Add(cards);

        if (s.Latest is { HasHealth: true } && s.Life is { } life)
        {
            page.Children.Add(Part(Life, LifePanel(d, life)));
            page.Children.Add(Part(PerDay, OnyxRedrawable.Of((redraw, rise) => PerDayPanel(d, redraw, rise))));
        }
        else page.Children.Add(Ui.Panel("Writes and wear", null, null, Parts.Note(DriveCards.NoHealth(s.HealthRefused, _rstInstalled))));
        page.Children.Add(Part(Temperature, TemperaturePanel(d)));
        page.Children.Add(Part(FreeSpace, FreeSpacePanel(d)));
        if (s.Latest is { HasHealth: true } latest)
        {
            var condition = Parts.Grid(250, [.. DriveCards.Condition(latest, 0)]);
            condition.Margin = new Thickness(0, 0, 0, 18.4);
            page.Children.Add(Part(Condition, condition));
        }
        if (d.AllWrites.Count > 0) page.Children.Add(ActivityPanel(d.AllWrites, d.AllReads));
        return page;
    }

    /* ------------------------------------------------------------ Activity */

    /// <summary>
    /// Bytes written a day as Onyx's heat map: the whole history in blocks of 26
    /// weeks stacked oldest first, the last ending today, one colour scale for
    /// all of them. A day the drive was off is a recorded zero; a day with no
    /// reading is "no data", never a quiet day.
    /// </summary>
    private static Border ActivityPanel(IReadOnlyList<DayWrites> days, IReadOnlyList<DayWrites> reads)
    {
        var today = days[^1].Date;
        var blocks = DailyBytes.Blocks(DailyBytes.Recorded(days), today);
        var key = new HeatmapKey(blocks, DailyBytes.Peak(days), v => Format.BytesText(v));
        var byDate = days.ToDictionary(d => d.Date);
        var read = reads.Where(d => d.State == DayState.Known).ToDictionary(d => d.Date);
        // A total of several days is no day's own: its cell has no colour, its tooltip and the summary say it.
        var totals = days.Where(d => d.SpansDays).ToDictionary(d => Heatmap.Iso(d.Date), DailyBytes.OverDays);
        var body = new StackPanel();
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            var head = new Grid { Margin = new Thickness(7, i == 0 ? 0 : 22, 7, 4) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(Ui.Text(Heatmap.BlockLabel(block), TextStyle.Small, 600));
            var total = Ui.Text(Format.BytesText(block.Total), TextStyle.Small, 500, OnyxTheme.TextDimBrush, numeric: true);
            Grid.SetColumn(total, 1);
            head.Children.Add(total);
            body.Children.Add(head);
            body.Children.Add(new HeatmapView(block, key, iso => Format.DayLong(Heatmap.Parse(iso)),
                noData: totals.GetValueOrDefault, details: iso => Detail(Heatmap.Parse(iso))));
        }
        var active = blocks.Sum(b => b.ActiveDays);
        body.Children.Add(HeatmapView.Legend(key,
            $"{Format.BytesText(blocks.Sum(b => b.Total))} written across {active} active {(active == 1 ? "day" : "days")}" +
            string.Concat(totals.Values.Select(t => $", and {t} counted at once"))));
        return Ui.Panel("Activity", null, null, body);

        TooltipDetail Detail(DateOnly date) => new(
            read.TryGetValue(date, out var r) ? [new("Read", Format.BytesText(DailyBytes.Bytes(r) ?? 0))] : null,
            byDate.GetValueOrDefault(date) switch
            {
                { State: DayState.Off } => "The drive was off all day",
                { IncludesGap: true } => "Includes writes from the unrecorded stretch before it",
                _ => null,
            });
    }

    /* ---------------------------------------------------------------- Life */

    private Border LifePanel(DriveDetail d, LifeEstimate life)
    {
        var body = new StackPanel { Spacing = 14 };
        var rated = (double?)life.RatedTbw;
        var written = (double)life.WrittenTb;
        var start = d.Written.Count > 0 ? d.Written[0].At : _now;
        var last = d.Written.Count > 0 ? d.Written[^1] : new TimePoint(_now, written);

        // Each pace is drawn from the newest reading to where it meets the
        // rating, cut at the horizon when it meets it later than that.
        var horizon = _now + Horizon;
        var projections = new List<Projected>();
        var end = _now;
        void Pace(DateOnly? at, Microsoft.UI.Xaml.Media.Brush brush)
        {
            if (at is not { } date || rated is not { } r) return;
            var when = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local.GetUtcOffset(date.ToDateTime(TimeOnly.MinValue)));
            var to = new TimePoint(when, r);
            if (when > horizon)
                to = new TimePoint(horizon, last.Value + (r - last.Value) * (horizon - last.At).TotalSeconds / Math.Max(1, (when - last.At).TotalSeconds));
            projections.Add(new Projected(last, to, brush));
            if (to.At > end) end = to.At;
        }
        Pace(life.End30, OnyxTheme.AccentBrightBrush);
        Pace(life.End90, OnyxTheme.TextDimBrush);
        // No projection: the axis ends at now, with a range to draw even on a first reading.
        if (end - start < TimeSpan.FromHours(1)) end = start.AddHours(1);

        var chart = new TimeLineChart(
            [new LineSeries("Written", OnyxTheme.AccentColor, [d.Written.ToList()], Fill: true)],
            start, end, Math.Max(rated ?? 0, written),
            Format.TbTick, v => $"{v:N2} TB written",
            rated is { } rr ? [new Reference(rr, $"{Format.Tbw(life.RatedTbw!.Value)} rating", OnyxTheme.TextDimBrush)] : null,
            projections, daily: true);
        var chartBody = new StackPanel();
        chartBody.Children.Add(chart);
        // The two paces are dashed: the key says which is which.
        if (projections.Count > 0)
            chartBody.Children.Add(new ChartLegend([
                new("Written", OnyxTheme.AccentColor),
                new("Last 30 days' pace", OnyxTheme.AccentBrightBrush.Color),
                new("Last 90 days' pace", OnyxTheme.TextDimBrush.Color),
            ]));
        body.Children.Add(chartBody);
        body.Children.Add(Parts.Note(LifeNote(life)));
        return Ui.Panel("Life", null, null, body);
    }

    private static string LifeNote(LifeEstimate life)
    {
        var used = life.UsedByWritesPercent is { } u ? $"{Format.BytesText((double)life.WrittenTb * 1e12)} of {Format.Tbw(life.RatedTbw!.Value)} written ({u:N1}%)." : $"{Format.BytesText((double)life.WrittenTb * 1e12)} written.";
        if (life.Rate30 is not { } r30)
            return $"{used} The projection needs {Projection.MinimumHistory.TotalDays:0} days of history.";
        string At(WriteRate? rate, DateOnly? end, string window) => rate is null ? ""
            : end is { } e ? $" At the last {window}' pace ({Format.BytesText((double)rate.TbPerDay * 1e12)} a day) the rating is reached {Format.Date(e)}."
            : $" At the last {window}' pace ({Format.BytesText((double)rate.TbPerDay * 1e12)} a day) it is more than a century away.";
        var paces = life.RatedTbw is null ? $" The last 30 days' pace is {Format.BytesText((double)r30.TbPerDay * 1e12)} a day."
            : At(life.Rate30, life.End30, "30 days") + At(life.Rate90, life.End90, "90 days");
        return $"{used}{paces} TBW is the warranty's limit, not a failure date.";
    }

    /* ---------------------------------------------------- Written and read */

    /// <summary>
    /// Bytes written or read a day, one at a time (Onyx's rule for two measures
    /// on different scales): on one axis a heavy day of reads flattens the
    /// writes, which are what wears the drive.
    /// </summary>
    private Border PerDayPanel(DriveDetail d, Action redraw, bool rise)
    {
        var days = _showReads ? d.Reads : d.Writes;
        var others = (_showReads ? d.Writes : d.Reads).ToDictionary(x => x.Date);
        var (title, verb, noun, other) = _showReads ? ("Read per day", "read", "reads", "Written") : ("Written per day", "written", "writes", "Read");
        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(new TrendChart(
            DailyBytes.Points(days), Format.BytesText, iso => Format.DayLong(Heatmap.Parse(iso)),
            Axes.ByteTick, iso => Format.DayShort(Heatmap.Parse(iso)), height: 280,
            details: p => Detail(Heatmap.Parse(p.Date))));
        var measured = days.Where(x => x.State != DayState.Unknown).ToList();
        var rst = d.Summary.Latest?.HealthSource == Core.Data.DriveReading.RstSource;
        if (measured.Count > 0)
        {
            // A day holding several days' total would be the busiest and lift
            // the average: it is left out and named.
            var left = measured.Where(x => x.SpansDays).ToList();
            measured = [.. measured.Where(x => !x.SpansDays)];
            var bytes = measured.Sum(x => DailyBytes.Bytes(x) ?? 0);
            var busiest = measured.MaxBy(x => x.Units ?? 0);
            var unknown = days.Count(x => x.State == DayState.Unknown);
            body.Children.Add(Parts.Note((
                (busiest is null ? "" : $"{Format.BytesText(bytes)} over {measured.Count} {(measured.Count == 1 ? "day" : "days")} with a reading, {Format.BytesText(bytes / measured.Count)} a day on average. " +
                $"Busiest: {Format.DayLong(busiest.Date)}, {Format.BytesText(DailyBytes.Bytes(busiest) ?? 0)}.") +
                (unknown > 0 ? $" {unknown} {(unknown == 1 ? "day has" : "days have")} no reading." : "") +
                string.Concat(left.Select(x => $" {(busiest is null ? "" : "Left out: ")}{Format.DayLong(x.Date)}, {Format.BytesText(DailyBytes.Bytes(x) ?? 0)} {verb} over {x.DaysCovered} days and counted at once.")) +
                // A caveat the chart cannot show: this drive's days run from one look to the next, not by the calendar.
                (rst ? $" Counted once a day through Intel RST: each day holds the {noun} since the count before." : "")).TrimStart()));
        }
        // One name per option whatever is shown, so the keyboard finds its way back after a press.
        var measure = OnyxSwitch.Of(
            [("written", "Written", "\uE70F", "Show bytes written per day"), ("read", "Read", "\uE736", "Show bytes read per day")],
            _showReads ? "read" : "written", key =>
            {
                _showReads = key == "read";
                redraw();
            });
        return Ui.Panel(title, null,
            OnyxSwitch.Aside(measure, Range("Per day range", [30, 90, 0], _writeDays, v => _writeDays = v)), body, rise);

        TooltipDetail? Detail(DateOnly date)
        {
            var day = days.FirstOrDefault(x => x.Date == date);
            if (day is null) return null;
            List<TooltipRow>? rows = others.TryGetValue(date, out var o) && o.State == DayState.Known
                ? [new(other, Format.BytesText(DailyBytes.Bytes(o) ?? 0))]
                : null;
            var note = day.State == DayState.Off ? "The drive was off all day"
                : day.IncludesGap ? $"Includes {noun} from the unrecorded stretch before it"
                : null;
            return new TooltipDetail(rows, note);
        }
    }

    /* --------------------------------------------------------- Temperature */

    private Border TemperaturePanel(DriveDetail d)
    {
        var warning = d.Summary.Latest?.WarningTemperatureC;
        var aside = Range("Temperature range", [7, 30], _tempDays, v => _tempDays = v);
        if (d.Temperatures.Count == 0)
            return Ui.Panel("Temperature", null, aside, Parts.Note("No temperature readings in this range."));
        var body = new StackPanel { Spacing = 14 };
        var max = d.Temperatures.Max(p => p.Value);
        // The axis starts at the ten below the coolest reading: from zero, a drive's whole range is a flat band.
        var floor = Math.Floor((d.Temperatures.Min(p => p.Value) - 1) / 10) * 10;
        body.Children.Add(new TimeLineChart(
            [new LineSeries("Temperature", OnyxTheme.AccentColor, Series.Runs(d.Temperatures, WriteHistory.ShortInterval), Fill: true)],
            HealthQueries.WindowStart(_now, _tempDays, _first), _now, Math.Max(max, warning ?? 0),
            v => $"{v:0}°C", v => $"{v:0}°C",
            warning is { } w ? [new Reference(w, $"Warns at {w}°C", OnyxTheme.WarningBrush)] : null, yMin: floor));
        body.Children.Add(Parts.Note($"Highest {max:0}°C, lowest {d.Temperatures.Min(p => p.Value):0}°C, over {d.Temperatures.Count} readings."));
        return Ui.Panel("Temperature", null, aside, body);
    }

    /* ---------------------------------------------------------- Free space */

    private Border FreeSpacePanel(DriveDetail d)
    {
        var aside = Range("Free space range", [30, 90, 0], _spaceDays, v => _spaceDays = v);
        if (d.FreeSpace.Count == 0 || d.FreeSpace.All(v => v.Free.Count == 0))
            return Ui.Panel("Free space", null, aside, Parts.Note("No free-space readings in this range."));
        var series = d.FreeSpace.Select((v, i) => new LineSeries(v.Letter, d.FreeSpace.Count == 1 ? OnyxTheme.AccentColor : OnyxTheme.Series(i),
            Series.Runs(v.Free, TimeSpan.FromHours(48)), Fill: d.FreeSpace.Count == 1)).ToList();
        var start = _spaceDays == 0 ? d.FreeSpace.Min(v => v.Free[0].At) : HealthQueries.WindowStart(_now, _spaceDays, _first);
        var body = new StackPanel { Spacing = 14 };
        var chartBody = new StackPanel();
        // The axis fits what is free, not the volume's size, or a full drive's line lies flat on the floor.
        var most = d.FreeSpace.Max(v => v.Free.Max(p => p.Value));
        // Where free space turns amber, once the volume has been near it.
        var low = d.FreeSpace is [var only] && only.Free.Min(p => p.Value) < only.TotalBytes * DriveCards.Low * 1.5 ? only.TotalBytes * DriveCards.Low : (double?)null;
        chartBody.Children.Add(new TimeLineChart(series, start, _now, Math.Max(most, low ?? 0),
            Axes.ByteTick, v => $"{Format.BytesText(v)} free", low is { } line ? [new Reference(line, "10% free", OnyxTheme.WarningBrush)] : null, daily: true));
        if (series.Count > 1) chartBody.Children.Add(new ChartLegend(series.Select(x => new LegendItem(x.Name, x.Color))));
        body.Children.Add(chartBody);
        body.Children.Add(Parts.Note(string.Join("  ·  ", d.FreeSpace.Select(v =>
            $"{v.Letter} {Format.BytesText(v.Free[^1].Value)} free of {Format.BytesText(v.TotalBytes)} ({Format.Percent(v.Free[^1].Value / v.TotalBytes * 100)})"))));
        return Ui.Panel("Free space", null, aside, body);
    }

    /* --------------------------------------------------------------- Parts */

    /// <summary>A panel's range drop-down, at its top right; a choice reloads the page in place.</summary>
    private OnyxPicker Range(string name, int[] options, int current, Action<int> set) =>
        RangePicker.Create(name, options, current, value =>
        {
            set(value);
            ctx.Redraw();
        });
}
