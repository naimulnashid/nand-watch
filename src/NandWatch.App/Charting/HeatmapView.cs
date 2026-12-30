using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NandWatch.Core.View;
using NandWatch.App.Theme;
using NandWatch.App.Views;
using Windows.Foundation;
using Windows.System;

namespace NandWatch.App.Charting;

/// <summary>
/// What a heat map's blocks and its legend share: the scale, the value's
/// words, and which step is lit. Hovering a legend square lights that step's
/// days in every block and says how many there are and what they span; a click
/// keeps it lit, and a second click lets go (rulebook: components, "Heat map").
/// </summary>
public sealed class HeatmapKey
{
    private readonly HeatmapStep[] _steps;
    private int? _hovered, _kept;

    /// <param name="blocks">Every block the legend stands for.</param>
    /// <param name="max">The top of the scale: the most in one day, shared by every block.</param>
    /// <param name="scale"><see cref="HeatmapScale.Root"/> for a measure whose peak is many times an ordinary day.</param>
    public HeatmapKey(IReadOnlyList<HeatmapBlock> blocks, long max, Func<long, string> format, HeatmapScale scale = HeatmapScale.Even)
    {
        Max = max;
        Format = format;
        Scale = scale;
        _steps = Heatmap.Steps(blocks, max, scale);
    }

    public long Max { get; }
    public Func<long, string> Format { get; }
    public HeatmapScale Scale { get; }

    /// <summary>The step whose days are lit; null for none. A hover shows over a kept one, so steps can still be compared.</summary>
    public int? Lit => _hovered ?? _kept;

    public int? Kept => _kept;

    public event Action? Changed;

    public int LevelOf(long value) => Heatmap.Level(value, Max, Scale);

    public void Hover(int? step)
    {
        if (_hovered == step) return;
        _hovered = step;
        Changed?.Invoke();
    }

    public void Keep(int step)
    {
        _kept = _kept == step ? null : step;
        Changed?.Invoke();
    }

    /// <summary>"23 days between 54 GB and 109 GB".</summary>
    public string Describe(int step)
    {
        var s = _steps[step];
        var days = $"{s.Days} {(s.Days == 1 ? "day" : "days")}";
        return step switch
        {
            0 => $"{days} at {Format(0)}",
            1 => $"{days} up to {Format(s.UpTo)}",
            5 => $"{days} over {Format(s.Above)}",
            _ => $"{days} between {Format(s.Above)} and {Format(s.UpTo)}",
        };
    }
}

/// <summary>
/// One block of the activity heat map (rulebook: components, "Heat map"): 26
/// week columns, a weekday column and a month row on one set of tracks, so
/// the three stay registered. Cells are fluid: the block fills its card and
/// the cells stay square.
/// </summary>
/// <remarks>
/// <para>Three kinds of cell, and conflating any two invents or hides history:
/// hidden (after today, or before the page starts) is not drawn; a day with
/// no data is the neutral <c>hm-none</c> with a ring; a recorded day, quiet
/// or not, takes the ramp. The <see cref="HeatmapKey"/> is shared, so that the
/// stacked blocks of the expanded page have one scale and one legend. The
/// block comes from <see cref="Heatmap.Recent"/> or <see cref="Heatmap.Expanded"/>.</para>
/// <para>One stop for Tab, not one per day: the arrows move from day to day,
/// Home and End to the first and last, Enter opens the day where it has a page.</para>
/// </remarks>
public sealed class HeatmapView : Canvas
{
    private const double DayColumn = 34, Gap = 3, MonthRow = 16, Gutter = 7, Dimmed = 0.15;

    private readonly HeatmapBlock _block;
    private readonly HeatmapKey _key;
    private readonly Func<string, string> _formatDay;
    private readonly string[] _dayLabels;
    private readonly Action<string>? _openDay;
    private readonly Func<string, string?>? _noData;
    private readonly Func<string, TooltipDetail?>? _details;
    private readonly string _today;
    private readonly ChartTooltip _tooltip;
    private readonly List<(HeatmapCell Cell, Rectangle Rect)> _cells = [];
    private double _lastWidth = -1;
    private int _hovered = -1, _focused = -1;

    /// <param name="formatDay">The worded date of the tooltip: "Thursday, 12 November 2026".</param>
    /// <param name="openDay">Where a click on a recorded day goes (a day page), given its ISO date. Optional.</param>
    /// <param name="noData">What the tooltip says of a day with no figure of its own, given its ISO date ("3.39 TB over 51 days"); null for "No data". Optional.</param>
    /// <param name="details">More about a recorded day for its tooltip, given its ISO date: facts under the figure, and a note. Optional.</param>
    /// <param name="today">The day outlined as today: the app's own where it keeps a time zone, else the PC's.</param>
    public HeatmapView(
        HeatmapBlock block, HeatmapKey key, Func<string, string> formatDay,
        DayOfWeek weekStart = Heatmap.DefaultWeekStart, Action<string>? openDay = null,
        Func<string, string?>? noData = null, Func<string, TooltipDetail?>? details = null, DateOnly? today = null)
    {
        _block = block;
        _key = key;
        _formatDay = formatDay;
        _dayLabels = Heatmap.DayLabels(weekStart);
        _openDay = openDay;
        _noData = noData;
        _details = details;
        _today = Heatmap.Iso(today ?? Heatmap.LocalToday());
        _tooltip = new ChartTooltip(this);
        UseSystemFocusVisuals = false;   // the ring is on the day, not round the whole map
        AutomationProperties.SetName(this, $"Heat map, {Heatmap.BlockLabel(block)}");
        key.Changed += Paint;
        SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - _lastWidth) < 0.5) return;
            _lastWidth = e.NewSize.Width;
            Draw();
        };
        GotFocus += (_, _) =>
        {
            if (FocusState == FocusState.Keyboard) FocusDay(_focused >= 0 ? _focused : _cells.Count - 1);
        };
        LostFocus += (_, _) =>
        {
            _focused = -1;
            _tooltip.Hide();
            Paint();
        };
        KeyDown += OnKey;
        Height = HeightFor(CellSize(1000));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private static double CellSize(double width) =>
        Math.Max(OnyxMetrics.HmCellMin, (width - Gutter * 2 - DayColumn - Gap * Heatmap.Weeks) / Heatmap.Weeks);

    private static double HeightFor(double cell) => Gutter + MonthRow + Gap + 7 * cell + 6 * Gap + Gutter;

    private void Draw()
    {
        Children.Clear();
        _cells.Clear();
        _hovered = -1;
        if (ActualWidth <= 0) return;
        var cell = CellSize(ActualWidth);
        Height = HeightFor(cell);
        double X(int column) => Gutter + DayColumn + Gap + column * (cell + Gap);
        double Y(int row) => Gutter + MonthRow + Gap + row * (cell + Gap);

        // Drawn after the skeleton walked the page, so it asks for itself: in a
        // skeleton the cells are bars, and there are no labels, rings or hovers.
        var skeleton = Skeleton.Contains(this);
        IsTabStop = !skeleton;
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
                Fill = skeleton ? Skeleton.Bar : c.Known ? OnyxTheme.Heat[_key.LevelOf(c.Total)] : OnyxTheme.HeatNoneBrush,
                CenterPoint = new Vector3((float)cell / 2, (float)cell / 2, 0),
                ScaleTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(140) },
                OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(140) },
            };
            SetLeft(rect, X(c.Column));
            SetTop(rect, Y(c.Row));
            Children.Add(rect);
            if (skeleton) continue;
            var index = _cells.Count;
            _cells.Add((c, rect));
            rect.PointerEntered += (_, _) =>
            {
                _hovered = index;
                Paint();
                ShowTip(index);
            };
            rect.PointerExited += (_, _) =>
            {
                if (_hovered == index) _hovered = -1;
                _tooltip.Hide();
                Paint();
            };
            if (_openDay is not null && c.Known)
            {
                OnyxCursor.Hand(rect);
                rect.Tapped += (_, _) => _openDay(c.Date);
            }
        }
        Paint();
    }

    /// <summary>Every day's edge, size and strength, from what is hovered, focused, lit in the legend, or today.</summary>
    private void Paint()
    {
        for (var i = 0; i < _cells.Count; i++)
        {
            var (c, rect) = _cells[i];
            var lit = _key.Lit is { } step && c.Known && _key.LevelOf(c.Total) == step;
            var pointed = i == _hovered || i == _focused;
            // The gutter is room for this growth: a last-column cell must not be clipped by the card.
            rect.Scale = pointed ? new Vector3(1.14f, 1.14f, 1) : Vector3.One;
            SetZIndex(rect, pointed ? 2 : c.Date == _today ? 1 : 0);
            rect.Opacity = _key.Lit is null || lit || pointed ? 1 : Dimmed;
            (rect.Stroke, rect.StrokeThickness) =
                i == _focused ? (OnyxTheme.FocusRingBrush, 2)
                : i == _hovered ? (OnyxTheme.TextFaintBrush, 1)
                : c.Date == _today ? (OnyxTheme.AccentBrightBrush, 2)
                // A day with no data carries a ring, so it can never read as a quiet one.
                : c.Known ? ((Brush)OnyxTheme.TransparentBrush, 1) : (OnyxTheme.HeatNoneRingBrush, 1);
        }
    }

    private void ShowTip(int index)
    {
        var (c, rect) = _cells[index];
        var at = new Point(GetLeft(rect) + rect.Width / 2, GetTop(rect) + rect.Height / 2);
        var tag = c.Date == _today ? "today" : null;
        if (c.Known)
        {
            var more = _details?.Invoke(c.Date);
            _tooltip.Show(at, _formatDay(c.Date), _key.Format(c.Total), tag, more?.Rows, more?.Note);
        }
        else _tooltip.Show(at, _formatDay(c.Date), note: _noData?.Invoke(c.Date) ?? "No data");
    }

    private void FocusDay(int index)
    {
        if (index < 0 || index >= _cells.Count) return;
        _focused = index;
        Paint();
        ShowTip(index);
        var c = _cells[index].Cell;
        var said = $"{_formatDay(c.Date)}: {(c.Known ? _key.Format(c.Total) : _noData?.Invoke(c.Date) ?? "No data")}";
        FrameworkElementAutomationPeer.FromElement(this)?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, said, "heatmap-day");
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (_cells.Count == 0) return;
        // The cells run down each week, so a day is one step and a week seven.
        var from = _focused >= 0 ? _focused : _cells.Count - 1;
        var to = e.Key switch
        {
            VirtualKey.Up => from - 1,
            VirtualKey.Down => from + 1,
            VirtualKey.Left => from - 7,
            VirtualKey.Right => from + 7,
            VirtualKey.Home => 0,
            VirtualKey.End => _cells.Count - 1,
            _ => -2,
        };
        if (to == -2)
        {
            if (e.Key != VirtualKey.Enter || _openDay is null || !_cells[from].Cell.Known) return;
            e.Handled = true;
            _openDay(_cells[from].Cell.Date);
            return;
        }
        e.Handled = true;   // or the page would scroll under the map
        FocusDay(Math.Clamp(to, 0, _cells.Count - 1));
    }

    /// <summary>
    /// The legend row, one row only: the summary on the left, an optional
    /// action (Expand) centred on the card, the Less to More scale on the right.
    /// A square of the scale lights its days (<see cref="HeatmapKey"/>), and the
    /// summary says what it holds for as long as it does.
    /// </summary>
    public static Grid Legend(HeatmapKey key, string summary, UIElement? action = null)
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
        var scale = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
        scale.Children.Add(OnyxText.Of("Less", TextStyle.Caption, OnyxTheme.TextFaintBrush, selectable: false));
        // The squares have a ground of their own: crossing the gap between two must not let go and light again.
        var squares = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Background = OnyxTheme.TransparentBrush, VerticalAlignment = VerticalAlignment.Center };
        var faces = new List<Border>();
        for (var i = 0; i < OnyxTheme.Heat.Length; i++)
        {
            var step = i;
            var face = new Border
            {
                Width = 13, Height = 13, CornerRadius = new CornerRadius(OnyxMetrics.RadiusXs), Background = OnyxTheme.Heat[i],
                BorderBrush = OnyxTheme.TransparentBrush, BorderThickness = new Thickness(1.5),
                CenterPoint = new Vector3(6.5f, 6.5f, 0),
                ScaleTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(140) },
            };
            faces.Add(face);
            var square = new Button
            {
                Content = face, Padding = new Thickness(0), MinWidth = 0, MinHeight = 0,
                Background = OnyxTheme.TransparentBrush, BorderThickness = new Thickness(0),
            };
            foreach (var state in new[] { "PointerOver", "Pressed" })
                square.Resources[$"ButtonBackground{state}"] = OnyxTheme.TransparentBrush;
            AutomationProperties.SetName(square, $"Show the {key.Describe(step)}");
            OnyxCursor.Hand(square);
            square.PointerEntered += (_, _) => key.Hover(step);
            // From the keyboard only: a click leaves the focus here, and would keep it lit after the pointer left.
            square.GotFocus += (_, _) =>
            {
                if (square.FocusState == FocusState.Keyboard) key.Hover(step);
            };
            square.LostFocus += (_, _) => key.Hover(null);
            square.Click += (_, _) => key.Keep(step);
            squares.Children.Add(square);
        }
        squares.PointerExited += (_, _) => key.Hover(null);
        squares.PointerCanceled += (_, _) => key.Hover(null);
        scale.Children.Add(squares);
        scale.Children.Add(OnyxText.Of("More", TextStyle.Caption, OnyxTheme.TextFaintBrush, selectable: false));
        Grid.SetColumn(scale, 2);
        legend.Children.Add(scale);
        key.Changed += () =>
        {
            left.Text = key.Lit is not { } lit ? summary
                : $"{key.Describe(lit)} · {(key.Kept == lit ? "click again to clear" : "click to keep")}";
            for (var i = 0; i < faces.Count; i++)
            {
                faces[i].BorderBrush = key.Lit == i ? OnyxTheme.TextBrush : key.Kept == i ? OnyxTheme.AccentBrightBrush : OnyxTheme.TransparentBrush;
                faces[i].Scale = key.Lit == i ? new Vector3(1.22f, 1.22f, 1) : Vector3.One;
            }
        };
        return legend;
    }
}
