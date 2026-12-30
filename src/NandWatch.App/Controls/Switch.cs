using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NandWatch.App.Theme;

namespace NandWatch.App.Controls;

/// <summary>
/// The joined switch in a card's head: two measures of one chart (Time |
/// Opens, Cost | Tokens) or two views of one list (Table | Grid). One pill
/// outline holds the options with a thin rule between them; the active one is
/// named in the accent, semibold, with no fill behind it, the others dim text
/// that brightens on hover (owner, 2026-12-16: two separate chips read as two
/// independent buttons, not one toggle). Rulebook: components, "Two measures
/// on different scales". Lifted from Screen Time Native 0.7.2, where AI Usage
/// Native had copied it.
/// </summary>
public static class OnyxSwitch
{
    /// <summary>
    /// The switch. <paramref name="changed"/> is called with an option's key
    /// when a different one is pressed; the caller redraws, usually through
    /// <see cref="OnyxRedrawable.Of"/>. Each option's <c>Name</c> is its
    /// automation name, and is how the redrawn card hands the keyboard back.
    /// </summary>
    /// <param name="bar">
    /// In the top bar, for a whole page's charts: a rectangle as tall as the
    /// bar's buttons, since nothing there is a pill (rulebook: ui, "Navigation" 4).
    /// </param>
    public static Border Of(IReadOnlyList<(string Key, string Label, string Glyph, string Name)> options, string current, Action<string> changed, bool bar = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < options.Count; i++)
        {
            var (key, label, glyph, name) = options[i];
            if (i > 0)
                row.Children.Add(new Border { Width = 1, Height = 18, Background = OnyxTheme.BorderBrush, VerticalAlignment = VerticalAlignment.Center });
            var active = current == key;
            var ink = active ? OnyxTheme.AccentBrightBrush : OnyxTheme.TextDimBrush;
            var icon = new FontIcon { Glyph = glyph, FontSize = 13, Foreground = ink, VerticalAlignment = VerticalAlignment.Center };
            var text = OnyxText.Of(label, TextStyle.Small, ink, active ? 600 : 500, selectable: false);
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            content.Children.Add(icon);
            content.Children.Add(text);
            var option = new Button
            {
                Content = content,
                Padding = bar ? new Thickness(12, 0, 12, 0) : new Thickness(12, 4, 12, 4),
                MinWidth = 0,
                MinHeight = 0,
                Background = OnyxTheme.TransparentBrush,
                BorderThickness = new Thickness(0),
                VerticalAlignment = bar ? VerticalAlignment.Stretch : VerticalAlignment.Center,
            };
            if (bar) option.CornerRadius = new CornerRadius(OnyxMetrics.RadiusSm);
            else Pill(option);
            foreach (var state in new[] { "PointerOver", "Pressed" })
            {
                option.Resources[$"ButtonBackground{state}"] = OnyxTheme.TransparentBrush;
                option.Resources[$"ButtonBorderBrush{state}"] = OnyxTheme.TransparentBrush;
            }
            if (!active)
            {
                option.PointerEntered += (_, _) => icon.Foreground = text.Foreground = OnyxTheme.TextBrush;
                option.PointerExited += (_, _) => icon.Foreground = text.Foreground = OnyxTheme.TextDimBrush;
            }
            AutomationProperties.SetName(option, name);
            // The hand on the option that would change something; the shown one is not a link.
            if (!active) OnyxCursor.Hand(option);
            option.Click += (_, _) =>
            {
                if (key != current) changed(key);
            };
            row.Children.Add(option);
        }
        var outline = new Border
        {
            Child = row,
            BorderBrush = OnyxTheme.BorderStrongBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (bar)
        {
            outline.Height = OnyxTopBar.ControlSize;
            outline.CornerRadius = new CornerRadius(OnyxMetrics.RadiusSm);
        }
        else Pill(outline);
        return outline;
    }

    /// <summary>
    /// Controls side by side in a card's head, in the order given (a switch
    /// and a range menu); a null is skipped.
    /// </summary>
    public static StackPanel Aside(params UIElement?[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Top };
        foreach (var item in items)
            if (item is FrameworkElement e)
            {
                e.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(e);
            }
        return row;
    }

    /// <summary>
    /// Onyx's pill radius: CSS clamps 999px to half the height, WinUI draws an
    /// ellipse, so the radius follows the element's own height.
    /// </summary>
    private static void Pill(Control c) => c.SizeChanged += (_, e) => c.CornerRadius = new CornerRadius(e.NewSize.Height / 2);

    private static void Pill(Border b) => b.SizeChanged += (_, e) => b.CornerRadius = new CornerRadius(e.NewSize.Height / 2);
}

/// <summary>
/// A card that redraws on its own: a switch or range menu inside it calls the
/// action it is given, and only this card is rebuilt, not the page, so no
/// other card rises again or re-queries. The control that had the keyboard
/// gets it back, matched by its automation name.
/// </summary>
public static class OnyxRedrawable
{
    /// <summary>
    /// <paramref name="build"/> makes the card, given the action that redraws
    /// it and whether to rise: true the first time, false on a redraw (an app
    /// with no rise-in ignores it).
    /// </summary>
    public static Border Of(Func<Action, bool, UIElement> build)
    {
        var host = new Border();
        void Redraw()
        {
            OnyxFocus.Keep(host, () => host.Child = build(Redraw, false));
        }
        host.Child = build(Redraw, true);
        return host;
    }
}
