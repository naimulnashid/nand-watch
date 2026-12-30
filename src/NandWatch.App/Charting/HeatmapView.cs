using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using NandWatch.Core.View;
using Windows.Foundation;
using NandWatch.App.Theme;
using NandWatch.App.Views;

namespace NandWatch.App.Charting;

/// <summary>
/// One block of the activity heat map (rulebook: components, "Heat map"): 26
/// week columns, a weekday column and a month row on one set of tracks, so
/// the three stay registered. Cells are fluid: the block fills its card and
/// the cells stay square.
/// </summary>
/// <remarks>
/// Three kinds of cell, and conflating any two invents or hides history:
/// hidden (after today, or before the page starts) is not drawn; a day with
/// no data is the neutral <c>hm-none</c> with a ring; a recorded day, quiet
/// or not, takes the ramp. <c>max</c> is passed in so that the stacked blocks
/// of the expanded page share one scale. The block comes from
/// <see cref="Heatmap.Recent"/> or <see cref="Heatmap.Expanded"/>.
/// </remarks>
public sealed class HeatmapView : Canvas
{
    private const double DayColumn = 34, Gap = 3, MonthRow = 16, Gutter = 7;

    private readonly HeatmapBlock _block;
    private readonly long _max;
    private readonly Func<long, string> _format;
    private readonly Func<string, string> _formatDay;
    private readonly string[] _dayLabels;
    private readonly Action<string>? _openDay;
    private readonly Func<string, string?>? _noData;
    private double _lastWidth = -1;

    /// <param name="formatDay">The worded date of the tooltip: "Thursday, 12 November 2026".</param>
    /// <param name="openDay">Where a click on a recorded day goes (a day page), given its ISO date. Optional.</param>
    /// <param name="noData">What the tooltip says of a day with no figure of its own, given its ISO date ("3.39 TB over 51 days"); null for "no data". Optional.</param>
    public HeatmapView(
        HeatmapBlock block, long max, Func<long, string> format, Func<string, string> formatDay,
        DayOfWeek weekStart = Heatmap.DefaultWeekStart, Action<string>? openDay = null,
        Func<string, string?>? noData = null)
    {
        _block = block;
        _max = max;
        _format = format;
        _formatDay = formatDay;
        _dayLabels = Heatmap.DayLabels(weekStart);
        _openDay = openDay;
        _noData = noData;
        SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - _lastWidth) < 0.5) return;
            _lastWidth = e.NewSize.Width;
            Draw();
        };
        Height = HeightFor(CellSize(1000));
    }

    private static double CellSize(double width) =>
        Math.Max(OnyxMetrics.HmCellMin, (width - Gutter * 2 - DayColumn - Gap * Heatmap.Weeks) / Heatmap.Weeks);

    private static double HeightFor(double cell) => Gutter + MonthRow + Gap + 7 * cell + 6 * Gap + Gutter;

    private void Draw()
    {
        Children.Clear();
        if (ActualWidth <= 0) return;
        var cell = CellSize(ActualWidth);
        Height = HeightFor(cell);
        double X(int column) => Gutter + DayColumn + Gap + column * (cell + Gap);
        double Y(int row) => Gutter + MonthRow + Gap + row * (cell + Gap);

        // Drawn after the skeleton walked the page, so it asks for itself: in a
        // skeleton the cells are bars, and there are no labels, rings or hovers.
        var skeleton = Skeleton.Contains(this);
        foreach (var (label, column) in skeleton ? [] : _block.Months)
        {
            var text = OnyxText.Of(label, TextStyle.Caption, OnyxTheme.TextFaintBrush, 500, selectable: false);
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // A month that starts in the last columns is anchored to the right edge, so it cannot overflow the grid.
            SetLeft(text, Math.Min(X(column), ActualWidth - Gutter - text.DesiredSize.Width));
            SetTop(text, Gutter - 3);
            Children.Add(text);
        }
        for (var row = 0; row < (skeleton ? 0 : 7); row++)
        {
            var text = OnyxText.Of(_dayLabels[row], TextStyle.Caption, OnyxTheme.TextFaintBrush, selectable: false);
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            SetLeft(text, Gutter);
            SetTop(text, Y(row) + (cell - text.DesiredSize.Height) / 2);
            Children.Add(text);
        }

        foreach (var c in _block.Cells)
        {
            if (c.Hidden) continue;
            var rect = new Rectangle
            {
                Width = cell, Height = cell, RadiusX = OnyxMetrics.RadiusXs, RadiusY = OnyxMetrics.RadiusXs,
                Fill = skeleton ? Skeleton.Bar : c.Known ? OnyxTheme.Heat[Heatmap.Level(c.Total, _max)] : OnyxTheme.HeatNoneBrush,
                // A day with no data carries a ring, so it can never read as a quiet one.
                Stroke = c.Known || skeleton ? OnyxTheme.TransparentBrush : OnyxTheme.HeatNoneRingBrush,
                StrokeThickness = 1,
                CenterPoint = new Vector3((float)cell / 2, (float)cell / 2, 0),
                ScaleTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(140) },
            };
            SetLeft(rect, X(c.Column));
            SetTop(rect, Y(c.Row));
            Children.Add(rect);
            if (skeleton) continue;
            var rest = rect.Stroke;
            // The gutter is room for this growth: a last-column cell must not be clipped by the card.
            rect.PointerEntered += (_, _) =>
            {
                rect.Scale = new Vector3(1.14f, 1.14f, 1);
                rect.Stroke = OnyxTheme.TextFaintBrush;
                SetZIndex(rect, 1);
            };
            rect.PointerExited += (_, _) =>
            {
                rect.Scale = Vector3.One;
                rect.Stroke = rest;
                SetZIndex(rect, 0);
            };
            if (_openDay is not null && c.Known) rect.Tapped += (_, _) => _openDay(c.Date);
            ToolTipService.SetToolTip(rect, $"{_formatDay(c.Date)}: {(c.Known ? _format(c.Total) : _noData?.Invoke(c.Date) ?? "no data")}");
        }
    }

    /// <summary>
    /// The legend row, one row only: the summary on the left, an optional
    /// action (Expand) centred on the card, the Less to More scale on the right.
    /// </summary>
    public static Grid Legend(string summary, UIElement? action = null)
    {
        var legend = new Grid { Margin = new Thickness(0, OnyxMetrics.Space4, 0, 0), ColumnSpacing = OnyxMetrics.Space4 };
        legend.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        legend.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        legend.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = OnyxText.Of(summary, TextStyle.Caption, OnyxTheme.TextFaintBrush, numeric: true);
        left.VerticalAlignment = VerticalAlignment.Center;
        legend.Children.Add(left);
        if (action is FrameworkElement middle)
        {
            Grid.SetColumn(middle, 1);
            legend.Children.Add(middle);
        }
        var scale = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        scale.Children.Add(OnyxText.Of("Less", TextStyle.Caption, OnyxTheme.TextFaintBrush, selectable: false));
        foreach (var brush in OnyxTheme.Heat)
            scale.Children.Add(new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(OnyxMetrics.RadiusXs), Background = brush, VerticalAlignment = VerticalAlignment.Center });
        scale.Children.Add(OnyxText.Of("More", TextStyle.Caption, OnyxTheme.TextFaintBrush, selectable: false));
        Grid.SetColumn(scale, 2);
        legend.Children.Add(scale);
        return legend;
    }
}
