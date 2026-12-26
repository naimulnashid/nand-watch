using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NandWatch.App.Theme;

namespace NandWatch.App.Controls;

/// <summary>
/// The range picker in a chart's panel head, AI Usage Native's: a drop-down
/// of day ranges, 0 meaning all of the history. One per chart: it changes
/// that chart only.
/// </summary>
public static class RangePicker
{
    public static string Label(int days) => days == 0 ? "All days" : days == 1 ? "Last day" : $"Last {days} days";

    public static ComboBox Create(string automationName, int[] options, int current, Action<int> onChange)
    {
        var box = new ComboBox
        {
            FontFamily = OnyxFonts.Sans,
            FontSize = OnyxText.Size(TextStyle.Small),
            FontWeight = OnyxFonts.Weight(550),
            Foreground = OnyxTheme.TextDimBrush,
            Background = OnyxTheme.SurfaceBrush,
            BorderBrush = OnyxTheme.BorderStrongBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(OnyxMetrics.RadiusSm),
            Padding = new Thickness(12, 5, 8, 5),
            MinHeight = 0,
            MinWidth = 0,
        };
        box.Resources["ComboBoxBackgroundPointerOver"] = OnyxTheme.SurfaceBrush;
        box.Resources["ComboBoxBorderBrushPointerOver"] = OnyxTheme.AccentBrush;
        box.Resources["ComboBoxForegroundPointerOver"] = OnyxTheme.TextBrush;
        box.Resources["ComboBoxBackgroundPressed"] = OnyxTheme.SurfaceBrush;
        box.Resources["ComboBoxBorderBrushPressed"] = OnyxTheme.AccentBrush;
        box.Resources["ComboBoxDropDownBackground"] = OnyxTheme.PopoverBrush;
        box.Resources["ComboBoxDropDownBorderBrush"] = OnyxTheme.BorderStrongBrush;
        foreach (var days in options)
            box.Items.Add(new ComboBoxItem { Content = Label(days), Tag = days, FontFamily = OnyxFonts.Sans, FontSize = OnyxText.Size(TextStyle.Small) });
        box.SelectedIndex = Math.Max(0, Array.IndexOf(options, current));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: int days } && days != current) onChange(days);
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, automationName);
        return Ui.Options(box);
    }
}
