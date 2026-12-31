using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NandWatch.Core.View;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using NandWatch.App.Theme;

namespace NandWatch.App.Charting;

/*
 * The charts (rulebook: components, "Charts"), drawn by hand to match the
 * web's Recharts charts in reference/web/Charts.tsx:
 *
 *   TrendChart    a daily value over time: one continuous line, a soft fill,
 *                 a dot on each day well above trend
 *   ColumnChart   a value per hour, per month, per category in a fixed order
 *   RankChart     a ranking of named things: horizontal bars, largest first
 *   StackedChart  a daily value split by named thing: one band each
 *   WeekdayChart  the average day for each day of the week: seven columns
 *   TimeOfDayChart the average day in six four-hour blocks, beside WeekdayChart
 *   MonthChart    the average day of each of the last twelve months, beside WeekdayChart
 *   DonutChart    shares of a whole, with the total in the centre
 *
 * Each takes values and the product's own formatters. Put one in a card whose
 * head holds the title and, on the right, the highest value or a range menu.
 * No colour and no font size is written here: both come from OnyxTheme.
 */

/// <summary>
/// A daily value over time. One continuous line with a soft fill: a day with
/// no recording is drawn at zero, so the line stays one line, and says "Not
/// recorded" in its tooltip. A day well above trend gets a dot in the line's
/// own colour and "above trend" beside its figure; never a second hue. A total
/// of several days (<see cref="DayPoint.Days"/>) is no day's own: the line
/// stays at zero there, a hollow dot marks it, and its label says how much over
/// how many days.
/// </summary>
public sealed class TrendChart : ChartSurface
{
    private const double Top = 8, Right = 28, Bottom = 4, Left = 4, TotalsRow = 24;

    private readonly IReadOnlyList<DayPoint> _days;
    private readonly Func<double, string> _format, _formatTick;
    private readonly Func<string, string> _formatDay, _formatAxisDay;
    private readonly double? _threshold;
    private readonly Func<DayPoint, TooltipDetail?>? _details;
    private readonly List<Point> _points = [];
    private Line? _cursor;
    private Ellipse? _activeDot;

    /// <param name="days">One point per calendar day: <see cref="Charts.FillDays"/>.</param>
    /// <param name="factor">The product's above-trend factor. Null marks nothing.</param>
    /// <param name="details">More about a recorded day for its tooltip: facts under the figure, and a note. Optional.</param>
    public TrendChart(
        IReadOnlyList<DayPoint> days, Func<double, string> format, Func<string, string> formatDay,
        Func<double, string>? formatTick = null, Func<string, string>? formatAxisDay = null,
        double? factor = null, double height = 300, bool animate = true,
        Func<DayPoint, TooltipDetail?>? details = null) : base(height, animate)
    {
        _details = details;
        _days = days;
        _format = format;
        _formatTick = formatTick ?? format;
        _formatDay = formatDay;
        _formatAxisDay = formatAxisDay ?? formatDay;
        _threshold = factor is { } f ? Charts.AboveTrendThreshold(days, f) : null;
    }

    protected override void Draw(bool animate)
    {
        _points.Clear();
        var plotLeft = Left + ChartKit.YAxisWidth;
        var plotRight = W - Right;
        var plotBottom = H - Bottom - ChartKit.XAxisHeight;
        var plotW = Math.Max(1, plotRight - plotLeft);

        // The totals' labels stand in a row above the plot, where no peak can cross them.
        var plotTop = _days.Any(IsTotal) ? Top + TotalsRow : Top;
        var top = ChartKit.YGrid(Plot, Charts.DailyMax(_days), _formatTick, plotLeft, plotRight, plotTop, plotBottom);
        double Y(double v) => plotBottom - (top > 0 ? v / top : 0) * (plotBottom - plotTop);

        var n = _days.Count;
        var xs = Enumerable.Range(0, n).Select(i => n == 1 ? plotLeft + plotW / 2 : plotLeft + i * plotW / (n - 1)).ToList();
        for (var i = 0; i < n; i++) _points.Add(new Point(xs[i], Y(_days[i].Own ?? 0)));
        ChartKit.CategoryLabels(Plot, [.. _days.Select(d => _formatAxisDay(d.Date))], xs, plotBottom + ChartKit.XAxisHeight / 2 + 2, 0, W);
        if (n == 0) return;

        var layer = new Canvas();
        var accent = OnyxTheme.AccentColor;
        if (n == 1)
        {
            layer.Children.Add(Dot(_points[0], 3, OnyxTheme.AccentBrush));
        }
        else
        {
            var fill = ChartKit.MonotoneFigure(_points);
            fill.Segments.Add(new LineSegment { Point = new Point(_points[^1].X, plotBottom) });
            fill.Segments.Add(new LineSegment { Point = new Point(_points[0].X, plotBottom) });
            fill.IsClosed = true;
            layer.Children.Add(new Path
            {
                Data = new PathGeometry { Figures = { fill } },
                Fill = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
                    GradientStops =
                    {
                        new GradientStop { Color = OnyxTheme.WithAlpha(accent, 0.5), Offset = 0 },
                        new GradientStop { Color = OnyxTheme.WithAlpha(accent, 0.02), Offset = 1 },
                    },
                },
            });
            layer.Children.Add(new Path
            {
                Data = new PathGeometry { Figures = { ChartKit.MonotoneFigure(_points) } },
                Stroke = OnyxTheme.AccentBrush, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round,
            });
        }
        // The line says where, the dot says "this one".
        for (var i = 0; i < n; i++)
            if (Charts.IsAboveTrend(_days[i].Own, _threshold)) layer.Children.Add(Dot(_points[i], 4.5, OnyxTheme.AccentBrush));
        Plot.Children.Add(layer);
        if (animate) ChartKit.RevealLeft(layer, W);
        MarkTotals(plotLeft, plotRight, plotBottom);

        _cursor = new Line { Stroke = OnyxTheme.AccentBrush, StrokeThickness = 1, StrokeDashArray = [4, 4], Visibility = Visibility.Collapsed, Y1 = plotTop, Y2 = plotBottom };
        _activeDot = Dot(new Point(0, 0), 5, OnyxTheme.AccentBrush);
        _activeDot.Visibility = Visibility.Collapsed;
        Plot.Children.Add(_cursor);
        Plot.Children.Add(_activeDot);
    }

    /// <summary>The totals of several days: a hollow dot on the line, and a label above it. Labels that would touch are dropped, the last one kept.</summary>
    private void MarkTotals(double plotLeft, double plotRight, double plotBottom)
    {
        const double labelY = Top + 4;
        var marked = Enumerable.Range(0, _days.Count).Where(i => IsTotal(_days[i])).ToList();
        if (marked.Count == 0) return;
        var labels = marked.Select(i => $"{_format(_days[i].Value!.Value)} {OverDays(_days[i])}").ToList();
        var centres = marked.Select(i => _points[i].X).ToList();
        var widths = labels.Select(l => ChartKit.MeasureText(l)).ToList();
        var keep = ChartScale.ThinLabels(centres, widths, 12, plotLeft, plotRight);
        for (var k = 0; k < marked.Count; k++)
        {
            var p = _points[marked[k]];
            if (keep.Contains(k))
            {
                var stem = ChartKit.VLine(p.X, labelY + 10, plotBottom, OnyxTheme.BorderStrongBrush);
                stem.StrokeDashArray = [2, 3];
                Plot.Children.Add(stem);
                ChartKit.Label(Plot, labels[k], ChartScale.ClampCentre(p.X, widths[k], plotLeft, plotRight), labelY, 0);
            }
            var ring = Dot(p, 4.5, OnyxTheme.SurfaceBrush);
            ring.Stroke = OnyxTheme.AccentBrush;
            Plot.Children.Add(ring);
        }
    }

    private static bool IsTotal(DayPoint day) => day is { Days: > 1, Value: not null };

    private static string OverDays(DayPoint day) => $"over {day.Days} days";

    private static Ellipse Dot(Point at, double r, Brush fill)
    {
        var dot = new Ellipse { Width = r * 2, Height = r * 2, Fill = fill, Stroke = OnyxTheme.SurfaceBrush, StrokeThickness = 2 };
        Canvas.SetLeft(dot, at.X - r);
        Canvas.SetTop(dot, at.Y - r);
        return dot;
    }

    protected override void OnHover(Point at)
    {
        if (_points.Count == 0 || _cursor is null || _activeDot is null) return;
        var index = Nearest(_points, at.X);
        var p = _points[index];
        _cursor.X1 = _cursor.X2 = p.X;
        _cursor.Visibility = Visibility.Visible;

        var day = _days[index];
        if (day.Value is not { } value)
        {
            _activeDot.Visibility = Visibility.Collapsed;
            Tooltip.Show(at, _formatDay(day.Date), note: "Not recorded");
            return;
        }
        Canvas.SetLeft(_activeDot, p.X - 5);
        Canvas.SetTop(_activeDot, p.Y - 5);
        _activeDot.Visibility = Visibility.Visible;
        var detail = _details?.Invoke(day);
        Tooltip.Show(at, _formatDay(day.Date), _format(value),
            day.Days > 1 ? OverDays(day) : Charts.IsAboveTrend(value, _threshold) ? "above trend" : null,
            detail?.Rows, detail?.Note);
    }

    internal static int Nearest(IReadOnlyList<Point> points, double x)
    {
        var best = 0;
        for (var i = 1; i < points.Count; i++)
            if (Math.Abs(points[i].X - x) < Math.Abs(points[best].X - x)) best = i;
        return best;
    }

    protected override void ClearHover()
    {
        base.ClearHover();
        if (_cursor is not null) _cursor.Visibility = Visibility.Collapsed;
        if (_activeDot is not null) _activeDot.Visibility = Visibility.Collapsed;
    }
}

/// <summary>What a chart adds to a day's tooltip beyond its figure: facts in rows, then a note.</summary>
public sealed record TooltipDetail(IReadOnlyList<TooltipRow>? Rows = null, string? Note = null);

/// <summary>One column: the axis label, the value, and a fuller title for the tooltip ("21:00 to 22:00").</summary>
public sealed record Column(string Label, double Value, string? Title = null);

/// <summary>A column's tooltip in place of the default figure and share of the total.</summary>
public sealed record ColumnTip(string Figure, string? Tag = null, IReadOnlyList<TooltipRow>? Rows = null, string? Note = null);

/// <summary>
/// A value per hour, per month, or per category in a fixed order: vertical
/// bars in the accent, in the order given. Every label is shown, so give a
/// chart of many columns a full row.
/// </summary>
public sealed class ColumnChart : ChartSurface
{
    private const double Top = 8, Right = 8, Bottom = 4, Left = 4;

    private readonly IReadOnlyList<Column> _columns;
    private readonly Func<double, string> _format, _formatTick;
    private readonly Func<int, ColumnTip>? _tip;
    private readonly double _total, _barMax;
    private readonly bool _everyLabel;
    private readonly List<(double X, double Width)> _bands = [];
    private Rectangle? _wash;
    private double _plotBottom;

    /// <param name="tip">A column's tooltip by index, where the share of the total means nothing (an average). Optional.</param>
    /// <param name="barMax">The widest a bar may be, centred in its slot; a few columns across a full row stay columns.</param>
    /// <param name="everyLabel">False drops labels that would touch (twelve months at half width); hours and weekdays show every one.</param>
    public ColumnChart(
        IReadOnlyList<Column> columns, Func<double, string> format, Func<double, string>? formatTick = null, double height = 260,
        bool animate = true, Func<int, ColumnTip>? tip = null, double barMax = double.PositiveInfinity, bool everyLabel = true)
        : base(height, animate)
    {
        _everyLabel = everyLabel;
        _columns = columns;
        _tip = tip;
        _barMax = barMax;
        _format = format;
        _formatTick = formatTick ?? format;
        _total = columns.Sum(c => c.Value);
    }

    protected override void Draw(bool animate)
    {
        _bands.Clear();
        var plotLeft = Left + ChartKit.YAxisWidth;
        var plotRight = W - Right;
        _plotBottom = H - Bottom - ChartKit.XAxisHeight;
        var plotW = Math.Max(1, plotRight - plotLeft);

        var top = ChartKit.YGrid(Plot, _columns.Count == 0 ? 0 : _columns.Max(c => c.Value), _formatTick, plotLeft, plotRight, Top, _plotBottom);
        double Y(double v) => _plotBottom - (top > 0 ? v / top : 0) * (_plotBottom - Top);

        _wash = new Rectangle { Fill = OnyxTheme.ChartCursorBrush, Visibility = Visibility.Collapsed, Height = _plotBottom - Top };
        Canvas.SetTop(_wash, Top);
        Plot.Children.Add(_wash);

        var band = plotW / Math.Max(1, _columns.Count);
        var gap = band * 0.11;
        var layer = new Canvas();
        var centres = new List<double>();
        for (var i = 0; i < _columns.Count; i++)
        {
            var x = plotLeft + i * band;
            _bands.Add((x, band));
            centres.Add(x + band / 2);
            if (_columns[i].Value <= 0) continue;
            var y = Y(_columns[i].Value);
            var width = Math.Max(1, Math.Min(band - 2 * gap, _barMax));
            layer.Children.Add(new Path
            {
                Data = ChartKit.RoundedTop(new Rect(x + (band - width) / 2, y, width, Math.Max(0.5, _plotBottom - y)), 5),
                Fill = OnyxTheme.AccentBrush,
            });
        }
        Plot.Children.Add(layer);
        ChartKit.CategoryLabels(Plot, [.. _columns.Select(c => c.Label)], centres, _plotBottom + ChartKit.XAxisHeight / 2 + 2, plotLeft, plotRight, every: _everyLabel);
        if (animate) ChartKit.GrowUp(layer, _plotBottom);
    }

    protected override void OnHover(Point at)
    {
        if (_wash is null) return;
        var index = _bands.FindIndex(b => at.X >= b.X && at.X < b.X + b.Width);
        if (index < 0 || at.Y > _plotBottom)
        {
            ClearHover();
            return;
        }
        _wash.Width = _bands[index].Width;
        Canvas.SetLeft(_wash, _bands[index].X);
        _wash.Visibility = Visibility.Visible;
        var column = _columns[index];
        if (_tip is not null)
        {
            var tip = _tip(index);
            Tooltip.Show(at, column.Title ?? column.Label, tip.Figure, tip.Tag, tip.Rows, tip.Note);
            return;
        }
        Tooltip.Show(at, column.Title ?? column.Label, _format(column.Value), $"{Charts.FormatShare(Charts.ShareOf(column.Value, _total))} of the total");
    }

    protected override void ClearHover()
    {
        base.ClearHover();
        if (_wash is not null) _wash.Visibility = Visibility.Collapsed;
    }
}

/// <summary>
/// The average day for each day of the week: seven columns in the accent, the
/// first day of the week first (Saturday unless the product has a setting).
/// Each column is the mean of that weekday's recorded days
/// (<see cref="Charts.WeekdayAverages"/>): an average, never a total. The
/// tooltip gives the average, the total and how many days it rests on. Until
/// every weekday has <see cref="Charts.WeekdayMinDays"/> recorded days it shows
/// a line at the chart's height instead, so nothing moves when it fills. The
/// card head holds the range menu, or, on a card without one, the busiest day
/// (<see cref="Callout"/>). Half width beside <see cref="TimeOfDayChart"/>.
/// The same chart as the web's WeekdayChart.
/// </summary>
public static class WeekdayChart
{
    /// <param name="days">The range the card shows, one point per calendar day: <see cref="Charts.FillDays"/>.</param>
    public static FrameworkElement Create(
        IEnumerable<DayPoint> days, Func<double, string> format, Func<double, string>? formatTick = null,
        int weekStart = 6, double height = Charts.WeekdayHeight, bool animate = true)
    {
        var week = Charts.WeekdayAverages(days, weekStart);
        if (!week.Enough)
        {
            return AverageColumns.Empty(
                $"Each day of the week needs {(Charts.WeekdayMinDays == 1 ? "a recorded day" : $"{Charts.WeekdayMinDays} recorded days")} to compare; this range has {week.RecordedDays} recorded {(week.RecordedDays == 1 ? "day" : "days")}.",
                height);
        }
        return AverageColumns.Plot(
            [.. week.Columns.Select(c => (c.Label, c.Name, c.Average, c.Total, $"From {Charts.WeekdayCount(c)}"))],
            format, formatTick, height, animate);
    }

    /// <summary>The card's callout: "Busiest day Monday · 3h 12m". Null when there is nothing to call out.</summary>
    public static string? Callout(IEnumerable<DayPoint> days, Func<double, string> format, int weekStart = 6)
    {
        var week = Charts.WeekdayAverages(days, weekStart);
        return week.Enough && week.Busiest is { } b ? $"Busiest day {b.Name} · {format(b.Average!.Value)}" : null;
    }
}

/// <summary>
/// The average day split into six blocks of four hours: which part of the day
/// carries the most. The weekday chart's partner, half width beside it, with
/// the same height, bars and tooltip. Every block is divided by the recorded
/// days (<see cref="Charts.TimeOfDayAverages"/>), so the six add up to the
/// average day. The same chart as the web's TimeOfDayChart.
/// </summary>
public static class TimeOfDayChart
{
    /// <param name="days">One entry per calendar day of the range, its 24 hours, or null hours when nothing was recorded.</param>
    public static FrameworkElement Create(
        IEnumerable<HourDay> days, Func<double, string> format, Func<double, string>? formatTick = null,
        double height = Charts.WeekdayHeight, bool animate = true)
    {
        var day = Charts.TimeOfDayAverages(days);
        var n = day.RecordedDays;
        if (!day.Enough)
        {
            return AverageColumns.Empty(
                $"The time of day needs {Charts.TimeOfDayMinDays} recorded days to compare; this range has {n} recorded {(n == 1 ? "day" : "days")}.",
                height);
        }
        var from = $"From {n} {(n == 1 ? "day" : "days")}";
        return AverageColumns.Plot([.. day.Blocks.Select(b => (b.Label, b.Title, b.Average, b.Total, from))], format, formatTick, height, animate);
    }

    /// <summary>The card's callout: "Busiest 20:00 · 1h 5m", the block's first hour, short enough for a half-width head. Null when there is nothing to call out.</summary>
    public static string? Callout(IEnumerable<HourDay> days, Func<double, string> format)
    {
        var day = Charts.TimeOfDayAverages(days);
        return day.Enough && day.Busiest is { } b ? $"Busiest {b.Label}:00 · {format(b.Average!.Value)}" : null;
    }
}

/// <summary>
/// The average day of each of the last twelve months, the weekday chart's
/// partner where the page already has an hour-of-day chart. An average per
/// recorded day, never a total (the current month is partial); the tooltip
/// gives the total. A month with no recorded day draws no bar. No range menu:
/// the card head shows <see cref="Callout"/>. The same chart as the web's MonthChart.
/// </summary>
public static class MonthChart
{
    /// <param name="days">Every recorded day, all history: <see cref="Charts.FillDays"/>.</param>
    public static FrameworkElement Create(
        IEnumerable<DayPoint> days, Func<double, string> format, Func<double, string>? formatTick = null,
        double height = Charts.WeekdayHeight, bool animate = true)
    {
        var year = Charts.MonthAverages(days);
        if (!year.Enough)
        {
            var n = year.Columns.Count(c => c.Days > 0);
            return AverageColumns.Empty($"Months need {Charts.MonthMin} with recorded days to compare; there {(n == 1 ? "is" : "are")} {n} so far.", height);
        }
        return AverageColumns.Plot(
            [.. year.Columns.Select(c => (c.Label, c.Title, c.Average, c.Total, $"From {c.Days} {(c.Days == 1 ? "day" : "days")}"))],
            format, formatTick, height, animate, everyLabel: false);
    }

    /// <summary>The card's callout: "Busiest November · 2.4 GB". Null when there is nothing to call out.</summary>
    public static string? Callout(IEnumerable<DayPoint> days, Func<double, string> format)
    {
        var year = Charts.MonthAverages(days);
        return year.Enough && year.Busiest is { } b ? $"Busiest {b.Title[..b.Title.IndexOf(' ')]} · {format(b.Average!.Value)}" : null;
    }
}

/// <summary>The plot both average charts draw, and their not-enough-days line at the chart's height.</summary>
internal static class AverageColumns
{
    public static ColumnChart Plot(
        IReadOnlyList<(string Label, string Title, double? Average, double Total, string From)> columns,
        Func<double, string> format, Func<double, string>? formatTick, double height, bool animate, bool everyLabel = true) =>
        new([.. columns.Select(c => new Column(c.Label, c.Average ?? 0, c.Title))], format, formatTick, height, animate, i =>
        {
            var c = columns[i];
            return new ColumnTip(format(c.Average ?? 0), "average", [new TooltipRow("Total", format(c.Total))], c.From);
        }, Charts.WeekdayBarMax, everyLabel);

    public static FrameworkElement Empty(string text, double height)
    {
        var empty = new Grid { Height = height };
        var line = OnyxText.Of(text, TextStyle.Small, OnyxTheme.TextDimBrush, wrap: true);
        line.HorizontalAlignment = HorizontalAlignment.Center;
        line.VerticalAlignment = VerticalAlignment.Center;
        line.TextAlignment = TextAlignment.Center;
        empty.Children.Add(line);
        return empty;
    }
}

/// <summary>
/// One bar of a ranking. <c>Color</c> is the thing's own colour as a hex, the
/// one it has in every other chart; null takes the accent. <c>Split</c> is
/// its two halves (received and sent), which must add up to <c>Value</c>.
/// </summary>
public sealed record RankBar(string Id, string Name, double Value, string? Color = null, bool HasPage = false, (double First, double Second)? Split = null);

/// <summary>
/// A ranking of named things: horizontal bars, largest first. The chart grows
/// taller with its bars, so a bar is the same thickness for four items or
/// fourteen. Every ranking on a page passes the same <c>labelWidth</c>, so
/// their bars start on one line. With <c>splitLabels</c> each bar is its two
/// halves stacked, the second a tint of the first. A bar whose thing has a
/// page opens it on click; the same link must also exist as text on the page.
/// </summary>
public sealed class RankChart : ChartSurface
{
    private const double Top = 4, Right = 44, Bottom = 4, Left = 4, BarSize = 30;

    private readonly IReadOnlyList<RankBar> _bars;
    private readonly Func<double, string> _format, _formatTick;
    private readonly double _labelWidth, _total;
    private readonly (string First, string Second)? _splitLabels;
    private readonly string _whole;
    private readonly Action<RankBar>? _open;
    private readonly Func<RankBar, TooltipDetail?>? _details;
    private readonly List<(double Y, double H)> _bands = [];
    private Rectangle? _wash;
    private int _hovered = -1;

    /// <param name="details">More about a bar for its tooltip, such as the measure the chart is not showing. Optional.</param>
    public RankChart(
        IEnumerable<RankBar> bars, Func<double, string> format, Func<double, string>? formatTick = null,
        double labelWidth = 140, (string First, string Second)? splitLabels = null, string whole = "the total",
        Action<RankBar>? open = null, bool animate = true, Func<RankBar, TooltipDetail?>? details = null)
        : this(Charts.Rank(bars, b => b.Value), format, formatTick, labelWidth, splitLabels, whole, open, animate, details) { }

    private RankChart(
        List<RankBar> ranked, Func<double, string> format, Func<double, string>? formatTick, double labelWidth,
        (string First, string Second)? splitLabels, string whole, Action<RankBar>? open, bool animate, Func<RankBar, TooltipDetail?>? details)
        : base(Charts.RankChartHeight(ranked.Count), animate)
    {
        _bars = ranked;
        _format = format;
        _formatTick = formatTick ?? format;
        _labelWidth = labelWidth;
        _splitLabels = splitLabels;
        _whole = whole;
        _open = open;
        _details = details;
        _total = ranked.Sum(b => b.Value);
        Plot.Tapped += (_, e) =>
        {
            var index = BandAt(e.GetPosition(Plot));
            if (index >= 0 && _bars[index].HasPage) _open?.Invoke(_bars[index]);
        };
    }

    private int BandAt(Point at) => _bands.FindIndex(b => at.Y >= b.Y && at.Y < b.Y + b.H);

    private static Color ColorOf(RankBar bar) => OnyxTheme.Parse(bar.Color) ?? OnyxTheme.AccentColor;

    protected override void Draw(bool animate)
    {
        _bands.Clear();
        var plotLeft = Left + _labelWidth;
        var plotRight = W - Right;
        var plotBottom = H - Bottom - ChartKit.XAxisHeight;
        var plotW = Math.Max(1, plotRight - plotLeft);

        var ticks = ChartScale.NiceTicks(_bars.Count == 0 ? 0 : _bars.Max(b => b.Value));
        var top = ticks[^1];
        double X(double v) => plotLeft + (top > 0 ? v / top : 0) * plotW;
        foreach (var tick in ticks)
        {
            Plot.Children.Add(ChartKit.VLine(X(tick), Top, plotBottom, OnyxTheme.ChartGridBrush));
            ChartKit.Label(Plot, _formatTick(tick), X(tick), plotBottom + ChartKit.XAxisHeight / 2 + 2, 0);
        }

        _wash = new Rectangle { Fill = OnyxTheme.ChartCursorBrush, Visibility = Visibility.Collapsed, Width = plotW };
        Canvas.SetLeft(_wash, plotLeft);
        Plot.Children.Add(_wash);

        var band = (plotBottom - Top) / Math.Max(1, _bars.Count);
        var barH = Math.Min(BarSize, band * 0.74);
        var layer = new Canvas();
        for (var i = 0; i < _bars.Count; i++)
        {
            var bar = _bars[i];
            var y = Top + i * band;
            _bands.Add((y, band));
            var centre = y + band / 2;
            NameLabel(bar.Name, centre);

            var color = ColorOf(bar);
            var first = _splitLabels is null ? bar.Value : bar.Split?.First ?? bar.Value;
            var second = _splitLabels is null ? 0 : bar.Split?.Second ?? 0;
            var firstW = Math.Max(0, X(first) - plotLeft);
            var wholeW = Math.Max(0, X(first + second) - plotLeft);
            var halves = ChartKit.SplitBar(new Rect(plotLeft, centre - barH / 2, wholeW, barH), firstW, 6, up: false);
            if (halves.First is { } one) layer.Children.Add(new Path { Data = one, Fill = new SolidColorBrush(color) });
            if (halves.Second is { } two) layer.Children.Add(new Path { Data = two, Fill = new SolidColorBrush(OnyxTheme.Tint(color)) });
        }
        Plot.Children.Add(layer);
        if (animate) ChartKit.GrowRight(layer, plotLeft);
    }

    /// <summary>Right-aligned against the bars; a name that does not fit is cut with an ellipsis and keeps its full text on hover.</summary>
    private void NameLabel(string name, double centre)
    {
        var block = OnyxText.Of(name, ChartKit.AxisStyle, OnyxTheme.TextFaintBrush, selectable: false);
        block.TextAlignment = TextAlignment.Right;
        block.Width = _labelWidth - 12;
        block.Measure(new Size(_labelWidth - 12, double.PositiveInfinity));
        if (ChartKit.MeasureText(name) > _labelWidth - 12) ToolTipService.SetToolTip(block, name);
        Canvas.SetLeft(block, Left);
        Canvas.SetTop(block, centre - block.DesiredSize.Height / 2);
        Plot.Children.Add(block);
    }

    protected override void OnHover(Point at)
    {
        if (_wash is null) return;
        var index = BandAt(at);
        if (index < 0)
        {
            ClearHover();
            return;
        }
        var bar = _bars[index];
        var linked = _open is not null && bar.HasPage;
        if (index != _hovered)
        {
            _hovered = index;
            ProtectedCursor = linked ? InputSystemCursor.Create(InputSystemCursorShape.Hand) : null;
        }
        _wash.Height = _bands[index].H;
        Canvas.SetTop(_wash, _bands[index].Y);
        _wash.Visibility = Visibility.Visible;

        var color = ColorOf(bar);
        List<TooltipRow>? rows = _splitLabels is { } labels && bar.Split is { } split
            ? [
                new(labels.First, _format(split.First), Charts.FormatShare(Charts.ShareOf(split.First, bar.Value)), color),
                new(labels.Second, _format(split.Second), Charts.FormatShare(Charts.ShareOf(split.Second, bar.Value)), OnyxTheme.Tint(color)),
            ]
            : null;
        var more = _details?.Invoke(bar);
        Tooltip.Show(at, bar.Name, _format(bar.Value), $"{Charts.FormatShare(Charts.ShareOf(bar.Value, _total))} of {_whole}",
            more is null ? rows : [.. rows ?? [], .. more.Rows ?? []], linked ? "Click the bar for details" : more?.Note, color);
    }

    protected override void ClearHover()
    {
        base.ClearHover();
        _hovered = -1;
        ProtectedCursor = null;
        if (_wash is not null) _wash.Visibility = Visibility.Collapsed;
    }
}

/// <summary>
/// A daily value split by named thing: one band per thing, stacked, so the
/// outline is the daily total. <c>series</c> and <c>days</c> come from
/// <see cref="Charts.StackDays"/>. The largest band is at the bottom and
/// "Others" on top in the neutral grey. A day with no recording is drawn at
/// zero and says "Not recorded"; the tooltip lists only the things active
/// that day, largest first, "Others" last. Add <see cref="Legend"/> under it.
/// </summary>
public sealed class StackedChart : ChartSurface
{
    private const double Top = 8, Right = 28, Bottom = 4, Left = 4;

    private readonly IReadOnlyList<StackSeries> _series;
    private readonly IReadOnlyList<StackDay> _days;
    private readonly Func<double, string> _format, _formatTick;
    private readonly Func<string, string> _formatDay, _formatAxisDay;
    private readonly List<Point> _tops = [];
    private Line? _cursor;

    public StackedChart(
        IReadOnlyList<StackSeries> series, IReadOnlyList<StackDay> days, Func<double, string> format, Func<string, string> formatDay,
        Func<double, string>? formatTick = null, Func<string, string>? formatAxisDay = null, double height = 340, bool animate = true)
        : base(height, animate)
    {
        _series = series;
        _days = days;
        _format = format;
        _formatTick = formatTick ?? format;
        _formatDay = formatDay;
        _formatAxisDay = formatAxisDay ?? formatDay;
    }

    /// <summary>A colour per band: its own, else the accent turned in steps; the remainder is the neutral grey.</summary>
    public static List<Color> BandColors(IReadOnlyList<StackSeries> series)
    {
        var unowned = 0;
        var colors = new List<Color>();
        foreach (var band in series) colors.Add(band.Remainder ? OnyxTheme.SeriesOtherColor : ChartKit.OwnOrTurned(band.Color, ref unowned));
        return colors;
    }

    /// <summary>The key for under the plot: high to low, "Others" last, each with its total.</summary>
    public ChartLegend Legend()
    {
        var colors = BandColors(_series);
        return new ChartLegend(_series.Select((band, i) => new LegendItem(band.Name, colors[i], band.Total, band.Remainder)), _format);
    }

    protected override void Draw(bool animate)
    {
        _tops.Clear();
        var plotLeft = Left + ChartKit.YAxisWidth;
        var plotRight = W - Right;
        var plotBottom = H - Bottom - ChartKit.XAxisHeight;
        var plotW = Math.Max(1, plotRight - plotLeft);

        var top = ChartKit.YGrid(Plot, _days.Count == 0 ? 0 : _days.Max(d => d.Total), _formatTick, plotLeft, plotRight, Top, plotBottom);
        double Y(double v) => plotBottom - (top > 0 ? v / top : 0) * (plotBottom - Top);

        var n = _days.Count;
        var xs = Enumerable.Range(0, n).Select(i => n == 1 ? plotLeft + plotW / 2 : plotLeft + i * plotW / (n - 1)).ToList();
        ChartKit.CategoryLabels(Plot, [.. _days.Select(d => _formatAxisDay(d.Date))], xs, plotBottom + ChartKit.XAxisHeight / 2 + 2, 0, W);
        for (var i = 0; i < n; i++) _tops.Add(new Point(xs[i], Y(_days[i].Total)));
        if (n < 2) return;

        var colors = BandColors(_series);
        var below = new double[n];
        var layer = new Canvas();
        for (var s = 0; s < _series.Count; s++)
        {
            var lower = xs.Select((x, i) => new Point(x, Y(below[i]))).ToList();
            for (var i = 0; i < n; i++) below[i] += _days[i].Values.GetValueOrDefault(_series[s].Key);
            var upper = xs.Select((x, i) => new Point(x, Y(below[i]))).ToList();

            // The band: along its top edge, then back along its bottom.
            var figure = ChartKit.MonotoneFigure(upper);
            figure.Segments.Add(new LineSegment { Point = lower[^1] });
            var back = ChartKit.MonotoneFigure([.. lower.AsEnumerable().Reverse()]);
            foreach (var segment in back.Segments.ToList())
            {
                back.Segments.Remove(segment);
                figure.Segments.Add(segment);
            }
            figure.IsClosed = true;
            layer.Children.Add(new Path { Data = new PathGeometry { Figures = { figure } }, Fill = new SolidColorBrush(OnyxTheme.WithAlpha(colors[s], 0.72)) });
            layer.Children.Add(new Path { Data = new PathGeometry { Figures = { ChartKit.MonotoneFigure(upper) } }, Stroke = new SolidColorBrush(colors[s]), StrokeThickness = 1 });
        }
        Plot.Children.Add(layer);
        if (animate) ChartKit.RevealLeft(layer, W, 700);

        _cursor = new Line { Stroke = OnyxTheme.AccentBrush, StrokeThickness = 1, StrokeDashArray = [4, 4], Visibility = Visibility.Collapsed, Y1 = Top, Y2 = plotBottom };
        Plot.Children.Add(_cursor);
    }

    protected override void OnHover(Point at)
    {
        if (_tops.Count == 0 || _cursor is null) return;
        var index = TrendChart.Nearest(_tops, at.X);
        _cursor.X1 = _cursor.X2 = _tops[index].X;
        _cursor.Visibility = Visibility.Visible;

        var day = _days[index];
        if (!day.Recorded)
        {
            Tooltip.Show(at, _formatDay(day.Date), note: "Not recorded");
            return;
        }
        var colors = BandColors(_series);
        var present = Charts.Rank(
            _series.Select((band, i) => (Band: band, Color: colors[i], Value: day.Values.GetValueOrDefault(band.Key))).Where(r => r.Value > 0),
            r => r.Value);
        // "Others" after the named things, as in the legend and the donut.
        var rows = present.Where(r => !r.Band.Remainder).Concat(present.Where(r => r.Band.Remainder))
            .Select(r => new TooltipRow(r.Band.Name, _format(r.Value), Charts.FormatShare(Charts.ShareOf(r.Value, day.Total)), r.Color)).ToList();
        Tooltip.Show(at, _formatDay(day.Date), _format(day.Total), rows: rows);
    }

    protected override void ClearHover()
    {
        base.ClearHover();
        if (_cursor is not null) _cursor.Visibility = Visibility.Collapsed;
    }
}

/// <summary>
/// Shares of a whole: a ring of slices, largest first from twelve o'clock,
/// the total in its centre. <c>slices</c> come from <see cref="Donut.Slices"/>
/// (the top nine and "Others"). Pointing at a slice fades every other one; a
/// slice whose item has a page opens it on click. The legend beside the ring
/// is the page's own, and its rows are the keyboard route to the same pages.
/// </summary>
public sealed class DonutChart : ChartSurface
{
    private const double Thickness = 0.32;

    private readonly IReadOnlyList<DonutSlice> _slices;
    private readonly string _total, _caption;
    private readonly Func<double, string> _format;
    private readonly Action<DonutSlice>? _open;
    private readonly List<(double From, double To)> _angles = [];
    private readonly List<Path?> _paths = [];
    private Point _centre;
    private double _outer;
    private int _hovered = -1;

    /// <param name="total">The total as the centre shows it: "31,167 MB".</param>
    /// <param name="caption">The short line under it: "across 13 apps".</param>
    public DonutChart(
        IReadOnlyList<DonutSlice> slices, string total, string caption, Func<double, string> format,
        Action<DonutSlice>? open = null, double size = 240, bool animate = true) : base(size, animate)
    {
        _slices = slices;
        _total = total;
        _caption = caption;
        _format = format;
        _open = open;
        Width = size;
        Plot.Tapped += (_, e) =>
        {
            var index = SliceAt(e.GetPosition(Plot));
            if (index >= 0 && _slices[index].HasPage) _open?.Invoke(_slices[index]);
        };
    }

    protected override void Draw(bool animate)
    {
        _angles.Clear();
        _paths.Clear();
        _outer = Math.Min(W, H) / 2;
        _centre = new Point(W / 2, H / 2);
        var inner = _outer * (1 - Thickness);

        var ring = new Canvas();
        var angles = Donut.Angles(_slices);
        var at = 0.0;
        for (var i = 0; i < _slices.Count; i++)
        {
            var span = _slices[i].Share / 100 * 360;
            _angles.Add((at, at + span));
            at += span;
            if (angles[i].Sweep <= 0.05)
            {
                _paths.Add(null);
                continue;
            }
            var path = Slice(angles[i].Start - 90, angles[i].Sweep, _outer, inner, OnyxTheme.Parse(_slices[i].Color) ?? OnyxTheme.SeriesOtherColor);
            _paths.Add(path);
            ring.Children.Add(path);
        }
        Plot.Children.Add(ring);
        if (animate) ChartKit.FadeIn(ring);

        // The stat style, shrunk to fit the hole: never larger than the style.
        var value = OnyxText.Of(_total, TextStyle.Stat, weight: 650, numeric: true, selectable: false);
        value.FontSize = Math.Min(OnyxText.Size(TextStyle.Stat), inner * 0.3);
        var caption = OnyxText.Of(_caption, TextStyle.Caption, OnyxTheme.TextFaintBrush, selectable: false);
        value.HorizontalAlignment = caption.HorizontalAlignment = HorizontalAlignment.Center;
        var centre = new StackPanel { IsHitTestVisible = false };
        centre.Children.Add(value);
        centre.Children.Add(caption);
        centre.Measure(new Size(W, H));
        Canvas.SetLeft(centre, _centre.X - centre.DesiredSize.Width / 2);
        Canvas.SetTop(centre, _centre.Y - centre.DesiredSize.Height / 2);
        Plot.Children.Add(centre);
    }

    /// <summary>An annular sector from <paramref name="start"/>, clockwise, in degrees.</summary>
    private Path Slice(double start, double sweep, double outer, double inner, Color fill)
    {
        // A full ring cannot be one arc.
        if (sweep >= 359.9) sweep = 359.9;
        Point On(double deg, double r) => new(_centre.X + r * Math.Cos(deg * Math.PI / 180), _centre.Y + r * Math.Sin(deg * Math.PI / 180));
        var large = sweep > 180;
        var figure = new PathFigure { StartPoint = On(start, outer), IsClosed = true, IsFilled = true };
        figure.Segments.Add(new ArcSegment { Point = On(start + sweep, outer), Size = new Size(outer, outer), IsLargeArc = large, SweepDirection = SweepDirection.Clockwise });
        figure.Segments.Add(new LineSegment { Point = On(start + sweep, inner) });
        figure.Segments.Add(new ArcSegment { Point = On(start, inner), Size = new Size(inner, inner), IsLargeArc = large, SweepDirection = SweepDirection.Counterclockwise });
        return new Path { Data = new PathGeometry { Figures = { figure } }, Fill = new SolidColorBrush(fill) };
    }

    private int SliceAt(Point at)
    {
        var dx = at.X - _centre.X;
        var dy = at.Y - _centre.Y;
        var r = Math.Sqrt(dx * dx + dy * dy);
        if (r > _outer || r < _outer * (1 - Thickness)) return -1;
        // Degrees clockwise from twelve o'clock.
        var deg = (Math.Atan2(dy, dx) * 180 / Math.PI + 90 + 360) % 360;
        return _angles.FindIndex(a => deg >= a.From && deg < a.To);
    }

    /// <summary>
    /// Raised with the hovered slice's index, or -1 when the pointer leaves
    /// the ring, so the legend beside it fades in step (rulebook: components,
    /// "Donut").
    /// </summary>
    public event Action<int>? Hovered;

    /// <summary>Fades every slice but one: call it from a legend row's hover with that row's index, or -1 to clear.</summary>
    public void Highlight(int index)
    {
        for (var i = 0; i < _paths.Count; i++)
            if (_paths[i] is { } path) path.Opacity = index < 0 || i == index ? 1 : 0.35;
    }

    protected override void OnHover(Point at)
    {
        var index = SliceAt(at);
        if (index < 0)
        {
            ClearHover();
            return;
        }
        var slice = _slices[index];
        if (index != _hovered)
        {
            _hovered = index;
            Highlight(index);
            Hovered?.Invoke(index);
            ProtectedCursor = _open is not null && slice.HasPage ? InputSystemCursor.Create(InputSystemCursorShape.Hand) : null;
        }
        Tooltip.Show(at, slice.Name, Charts.FormatShare(slice.Share), _format(slice.Value),
            note: slice.Remainder ? $"{slice.Count} items combined" : null, mark: OnyxTheme.Parse(slice.Color) ?? OnyxTheme.SeriesOtherColor);
    }

    protected override void ClearHover()
    {
        base.ClearHover();
        _hovered = -1;
        ProtectedCursor = null;
        Highlight(-1);
        Hovered?.Invoke(-1);
    }
}
