using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NandWatch.App.Theme;
using NandWatch.Core.View;
using Windows.Foundation;

namespace NandWatch.App.Charting;

/// <summary>
/// What NAND Watch's own charts add to Onyx's <see cref="ChartKit"/>: a real
/// time axis, dashed references, byte ticks. Everything else (the grid, the
/// labels, the curves, the animations) is the copied kit's.
/// </summary>
public static class Axes
{
    /// <summary>A byte tick without trailing zeros: "15 GB", "1.5 TB".</summary>
    public static string ByteTick(double bytes)
    {
        var (value, unit) = Format.Bytes(bytes);
        if (value.Contains('.')) value = value.TrimEnd('0').TrimEnd('.');
        return $"{value} {unit}";
    }

    /// <summary>Time labels under a time axis, at round local times (<see cref="TimeTicks"/>).</summary>
    public static void TimeLabels(Canvas canvas, DateTimeOffset start, DateTimeOffset end, Func<DateTimeOffset, double> x, double y, double width)
    {
        var maxTicks = Math.Max(2, (int)(width / 90));
        foreach (var t in TimeTicks.For(start, end, TimeZoneInfo.Local, maxTicks))
            ChartKit.Label(canvas, t.Label, ChartScale.ClampCentre(x(t.At), ChartKit.MeasureText(t.Label), 0, width), y, 0);
    }

    /// <summary>A dashed horizontal reference (a rating, a warning temperature), labelled at its right end.</summary>
    public static void Reference(Canvas canvas, double y, double plotLeft, double plotRight, string label, Brush brush)
    {
        canvas.Children.Add(new Line { X1 = plotLeft, X2 = plotRight, Y1 = y, Y2 = y, Stroke = brush, StrokeThickness = 1.5, StrokeDashArray = [5, 4] });
        ChartKit.Label(canvas, label, plotRight - 4, y - 12, 1, brush: brush);
    }

    public static Ellipse Dot(Point at, double r, Brush fill)
    {
        var dot = new Ellipse { Width = r * 2, Height = r * 2, Fill = fill, Stroke = OnyxTheme.SurfaceBrush, StrokeThickness = 2 };
        Canvas.SetLeft(dot, at.X - r);
        Canvas.SetTop(dot, at.Y - r);
        return dot;
    }

    /// <summary>"No reading": a day nothing was collected and a quiet day are different answers.</summary>
    public static TextBlock NoData(string text = "No reading") => Ui.Text(text, TextStyle.Small, 400, OnyxTheme.TextDimBrush);
}
