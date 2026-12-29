using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace NandWatch.App.Controls;

/// <summary>
/// Lucide's line icons, the set Onyx uses, for the marks Windows' own icon
/// font draws in another style. ISC and MIT: see THIRD-PARTY-NOTICES.md.
/// </summary>
public static class LineIcon
{
    /// <summary>One icon in its 24-unit square, scaled to <paramref name="size"/>.</summary>
    public static Viewbox Of(string data, Brush brush, double size = 16, double stroke = 2)
    {
        var box = new Canvas { Width = 24, Height = 24 };
        // Path data has no parser of its own in code; XAML's is the one there is.
        var path = (Path)XamlReader.Load($"<Path xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Data=\"{data}\"/>");
        path.Stroke = brush;
        path.StrokeThickness = stroke;
        path.StrokeStartLineCap = path.StrokeEndLineCap = PenLineCap.Round;
        path.StrokeLineJoin = PenLineJoin.Round;
        box.Children.Add(path);
        var icon = new Viewbox { Width = size, Height = size, Child = box, VerticalAlignment = VerticalAlignment.Center };
        // Always beside words that say the same.
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        return icon;
    }

    /// <summary>Lucide "gauge".</summary>
    public const string LifeUsed =
        "M12 14 l4 -4 M3.34 19 a10 10 0 1 1 17.32 0";

    /// <summary>Lucide "heart-pulse".</summary>
    public const string Estimate =
        "M2 9.5 a5.5 5.5 0 0 1 9.591 -3.676 a0.56 0.56 0 0 0 0.818 0 A5.49 5.49 0 0 1 22 9.5 c0 2.29 -1.5 4 -3 5.5 l-5.492 5.313 a2 2 0 0 1 -3 0.019 L5 15 c-1.5 -1.5 -3 -3.2 -3 -5.5 M3.22 13 H9.5 l0.5 -1 l2 4.5 l2 -7 l1.5 3.5 h5.27";

    /// <summary>Lucide "layers".</summary>
    public const string Spare =
        "M12.83 2.18 a2 2 0 0 0 -1.66 0 L2.6 6.08 a1 1 0 0 0 0 1.83 l8.58 3.91 a2 2 0 0 0 1.66 0 l8.58 -3.9 a1 1 0 0 0 0 -1.83 Z M2 12 a1 1 0 0 0 0.58 0.91 l8.6 3.91 a2 2 0 0 0 1.65 0 l8.58 -3.9 A1 1 0 0 0 22 12 M2 17 a1 1 0 0 0 0.58 0.91 l8.6 3.91 a2 2 0 0 0 1.65 0 l8.58 -3.9 A1 1 0 0 0 22 17";

    /// <summary>Lucide "trending-up".</summary>
    public const string Pace =
        "M16 7 h6 v6 M22 7 l-8.5 8.5 l-5 -5 L2 17";

    /// <summary>Lucide "thermometer".</summary>
    public const string Temperature =
        "M14 4 v10.54 a4 4 0 1 1 -4 0 V4 a2 2 0 0 1 4 0";

    /// <summary>Lucide "clock".</summary>
    public const string PowerOn =
        "M2 12 a10 10 0 1 0 20 0 a10 10 0 1 0 -20 0 Z M12 6 v6 l4 2";

    /// <summary>Lucide "zap-off".</summary>
    public const string UnsafeShutdowns =
        "M10.768 5.111 L13.44 2.44 a1.5 1.5 0 0 1 2.474 1.561 l-1.633 4.625 M18.889 13.232 l0.672 -0.672 A1.5 1.5 0 0 0 18.5 10 h-2.844 M2 2 l20 20 M7.94 7.94 l-3.5 3.499 A1.5 1.5 0 0 0 5.5 14 h4.002 a0.5 0.5 0 0 1 0.471 0.666 L8.086 20 a1.5 1.5 0 0 0 2.475 1.56 l5.5 -5.5";

    /// <summary>Lucide "triangle-alert".</summary>
    public const string MediaErrors =
        "M21.73 18 l-8 -14 a2 2 0 0 0 -3.48 0 l-8 14 A2 2 0 0 0 4 21 h16 a2 2 0 0 0 1.73 -3 M12 9 v4 M12 17 h0.01";

    /// <summary>Lucide "scroll-text".</summary>
    public const string ErrorLog =
        "M15 12 h-5 M15 8 h-5 M19 17 V5 a2 2 0 0 0 -2 -2 H4 M8 21 h12 a2 2 0 0 0 2 -2 v-1 a1 1 0 0 0 -1 -1 H11 a1 1 0 0 0 -1 1 v1 a2 2 0 1 1 -4 0 V5 a2 2 0 1 0 -4 0 v2 a1 1 0 0 0 1 1 h3";

    /// <summary>Lucide "history".</summary>
    public const string LastRun =
        "M3 12 a9 9 0 1 0 9 -9 a9.75 9.75 0 0 0 -6.74 2.74 L3 8 M3 3 v5 h5 M12 7 v5 l4 2";

    /// <summary>Lucide "calendar-clock".</summary>
    public const string NextRun =
        "M16 2 v3 M17 15.5 v1.7 l1 0.625 M21 8.936 V5 a2 2 0 0 0 -2 -2 H5 a2 2 0 0 0 -2 2 v14 a2 2 0 0 0 2 2 h3.935 M3 9 h9.873 M8 2 v3 M12 17 a5 5 0 1 0 10 0 a5 5 0 1 0 -10 0 Z";

    /// <summary>Lucide "database-backup".</summary>
    public const string Backup =
        "M3 5 a9 3 0 1 0 18 0 a9 3 0 1 0 -18 0 Z M3 12 a9 3 0 0 0 5 2.69 M21 9.3 V5 M3 5 v14 a9 3 0 0 0 6.47 2.88 M12 12 v4 h4 M13 20 a5 5 0 0 0 9 -3 a4.5 4.5 0 0 0 -4.5 -4.5 c-1.33 0 -2.54 0.54 -3.41 1.41 L12 16";

    /// <summary>Lucide "activity".</summary>
    public const string Readings =
        "M22 12 h-2.48 a2 2 0 0 0 -1.93 1.46 l-2.35 8.36 a0.25 0.25 0 0 1 -0.48 0 L9.24 2.18 a0.25 0.25 0 0 0 -0.48 0 l-2.35 8.36 A2 2 0 0 1 4.49 12 H2";

    /// <summary>Lucide "memory-stick".</summary>
    public const string Drive =
        "M12 12 v-2 M12 18 v-2 M16 12 v-2 M16 18 v-2 M2 11 h1.5 M20 18 v-2 M20.5 11 H22 M4 18 v-2 M8 12 v-2 M8 18 v-2 M4 6 h16 a2 2 0 0 1 2 2 v6 a2 2 0 0 1 -2 2 h-16 a2 2 0 0 1 -2 -2 v-6 a2 2 0 0 1 2 -2 Z";

    /// <summary>Lucide "pencil".</summary>
    public const string Edit =
        "M21.174 6.812 a1 1 0 0 0 -3.986 -3.987 L3.842 16.174 a2 2 0 0 0 -0.5 0.83 l-1.321 4.352 a0.5 0.5 0 0 0 0.623 0.622 l4.353 -1.32 a2 2 0 0 0 0.83 -0.497 Z M15 5 l4 4";

    /// <summary>Lucide "chart-line".</summary>
    public const string Chart =
        "M3 3 v16 a2 2 0 0 0 2 2 h16 M19 9 l-5 5 l-4 -4 l-3 3";
}
