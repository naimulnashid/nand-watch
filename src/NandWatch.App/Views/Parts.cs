using System.Globalization;
using NandWatch.App.Controls;
using NandWatch.App.Theme;
using NandWatch.Core.View;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace NandWatch.App.Views;

/// <summary>Pieces more than one page draws.</summary>
public static class Parts
{
    /// <summary>The page's h1 and the line under it.</summary>
    public static StackPanel PageHead(string title, string? sub, UIElement? before = null, UIElement? after = null)
    {
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 35) };
        if (before is not null) head.Children.Add(before);
        var h1 = Ui.Text(title, TextStyle.H1, 600, spacing: -0.02);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHeadingLevel(h1, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        // A drive's name is the owner's, so it can be longer than the window.
        h1.TextTrimming = TextTrimming.CharacterEllipsis;
        h1.IsTextTrimmedChanged += (t, _) => Ui.SetTip(t, title);
        head.Children.Add(h1);
        if (sub is not null)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11, Margin = new Thickness(0, 6, 0, 0) };
            line.Children.Add(Ui.Text(sub, TextStyle.Small, 400, OnyxTheme.TextDimBrush, wrap: true));
            if (after is not null) line.Children.Add(after);
            head.Children.Add(line);
        }
        return head;
    }

    /// <summary>
    /// A page under another one, headed in one row so its figures start high
    /// (rulebook: ui, "Navigation" 11): back, mark, name, and the page's own
    /// button at the right end. A name too long for the row ends in an
    /// ellipsis and shows itself whole on hover.
    /// </summary>
    /// <param name="tip">What the name means, when that needs saying.</param>
    /// <param name="badge">Right after the name: "Hidden".</param>
    public static Grid SubpageHead(string backTo, Action goBack, string title, FrameworkElement mark, FrameworkElement action,
        FrameworkElement? badge = null, string? tip = null)
    {
        var row = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 0, 0, 24) };
        void Add(FrameworkElement part, GridLength width)
        {
            part.VerticalAlignment = VerticalAlignment.Center;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            Microsoft.UI.Xaml.Controls.Grid.SetColumn(part, row.ColumnDefinitions.Count - 1);
            row.Children.Add(part);
        }
        var h1 = Ui.Text(title, TextStyle.H1, 600, spacing: -0.02);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHeadingLevel(h1, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        h1.TextTrimming = TextTrimming.CharacterEllipsis;
        h1.IsTextTrimmedChanged += (_, _) => Tip();
        Tip();
        void Tip() => ToolTipService.SetToolTip(h1, h1.IsTextTrimmed ? Ui.TipContent(tip is null ? title : $"{title}\n{tip}") : tip is null ? null : Ui.TipContent(tip));

        // The badge follows the name, so the two share the column that gives way.
        var name = new Grid { ColumnSpacing = 12, HorizontalAlignment = HorizontalAlignment.Left };
        name.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        name.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        name.Children.Add(h1);
        if (badge is not null)
        {
            badge.VerticalAlignment = VerticalAlignment.Center;
            Microsoft.UI.Xaml.Controls.Grid.SetColumn(badge, 1);
            name.Children.Add(badge);
        }
        Add(BackButton(backTo, goBack), GridLength.Auto);
        Add(mark, GridLength.Auto);
        Add(name, new GridLength(1, GridUnitType.Star));
        Add(action, GridLength.Auto);
        return row;
    }

    /// <summary>The arrow back to the page above, outlined, the size of the top bar's buttons; where it goes is its tooltip.</summary>
    public static Button BackButton(string to, Action go)
    {
        var button = Ui.Button(new FontIcon { Glyph = "\uE72B", FontSize = 16, Foreground = OnyxTheme.TextBrush }, padding: new Thickness(0), onPage: true);
        button.Width = button.Height = OnyxTopBar.ControlSize;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"Back to {to}");
        ToolTipService.SetToolTip(button, $"Back to {to}");
        button.Click += (_, _) => go();
        return button;
    }

    /// <summary>The small uppercase label over a figure.</summary>
    public static TextBlock StatLabel(string text)
    {
        var label = Ui.Caps(text);
        label.IsTextSelectionEnabled = false;
        return label;
    }

    /// <summary>
    /// A figure in the stat style with its unit set smaller and dimmer beside
    /// it (Onyx: "units sit beside the figure, smaller and in text-dim"),
    /// counting up once. The unit is a fraction of the figure, never a size
    /// of its own.
    /// </summary>
    public static StackPanel NumberValue(double value, Func<double, string> format, string? unit, Brush? brush = null)
    {
        var size = OnyxText.Size(TextStyle.Stat);
        // A percent or degree sign belongs to its number; a word stands apart from it.
        var attached = unit is not null && unit[0] is '%' or '°';
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = attached ? 0 : size * 0.12 };
        var number = Ui.Text("", TextStyle.Stat, 650, brush ?? OnyxTheme.TextBrush, -0.035, numeric: true);
        CountUp.Apply(number, value, format);
        row.Children.Add(number);
        if (unit is not null)
        {
            var unitText = Ui.Text(unit, TextStyle.Stat, 600, OnyxTheme.TextDimBrush);
            unitText.FontSize = size * 0.42;
            unitText.CharacterSpacing = 0;
            unitText.VerticalAlignment = VerticalAlignment.Bottom;
            unitText.Margin = new Thickness(0, 0, 0, size * 0.14);
            row.Children.Add(unitText);
        }
        return row;
    }

    /// <summary>A whole number with thousands separators, counting up.</summary>
    public static StackPanel CountValue(long n, string? unit = null, Brush? brush = null) =>
        NumberValue(n, v => Math.Round(v).ToString("N0", CultureInfo.GetCultureInfo("en-US")), unit, brush);

    /// <summary>A figure that is text, not a number (a time, "not read"): no count-up.</summary>
    public static TextBlock TextValue(string text, Brush? brush = null) =>
        Ui.Text(text, TextStyle.Stat, 650, brush ?? OnyxTheme.TextBrush, -0.035, numeric: true);

    /// <summary>
    /// A figure card: label, a value, a line under it. What the figure means,
    /// where the label does not say it, is <paramref name="tip"/>: on hover and
    /// to a screen reader, not a line on every card (rulebook: ui, "Text").
    /// <paramref name="icon"/> is one of <see cref="LineIcon"/>'s;
    /// <paramref name="bar"/> goes between the figure and its line.
    /// </summary>
    public static Border FigureCard(string icon, string label, UIElement value, string? sub, int delay = 0, string? tip = null, FrameworkElement? bar = null)
    {
        var stack = new StackPanel();
        var name = StatLabel(label);
        var head = new Grid { ColumnSpacing = 8 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(LineIcon.Of(icon, OnyxTheme.TextFaintBrush));
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(name, 1);
        head.Children.Add(name);
        stack.Children.Add(head);
        if (value is FrameworkElement fe) fe.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(value);
        if (bar is not null)
        {
            bar.Margin = new Thickness(0, 10, 0, 4);
            stack.Children.Add(bar);
        }
        if (sub is not null)
        {
            var s = Ui.Text(sub, TextStyle.Small, 400, OnyxTheme.TextDimBrush, wrap: true);
            s.Margin = new Thickness(0, 6, 0, 0);
            stack.Children.Add(s);
        }
        var card = Ui.Card(stack, new Thickness(25.6), hover: true);
        if (tip is not null)
        {
            Ui.SetTip(card, tip);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(name, tip);
        }
        Ui.Rise(card, delay);
        return card;
    }

    /// <summary>A card that leads somewhere, by a click or by Enter: a figure to the chart behind it.</summary>
    public static T Linked<T>(T card, string to, Action open) where T : FrameworkElement
    {
        OnyxCursor.Hand(card);
        card.IsTabStop = true;
        card.UseSystemFocusVisuals = true;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(card, to);
        card.Tapped += (_, _) => open();
        card.KeyDown += (_, e) =>
        {
            if (e.Key is not (global::Windows.System.VirtualKey.Enter or global::Windows.System.VirtualKey.Space)) return;
            e.Handled = true;
            open();
        };
        return card;
    }

    /// <summary>
    /// The right-aligned callout in a card head: "HEAVIEST DAY  Jul 6" over the
    /// figure in the accent. Every chart card names its headline figure.
    /// </summary>
    public static StackPanel Callout(string label, string detail, string value)
    {
        var box = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, HorizontalAlignment = HorizontalAlignment.Right };
        var l = Ui.Caps(label);
        l.VerticalAlignment = VerticalAlignment.Bottom;
        head.Children.Add(l);
        head.Children.Add(Ui.Text(detail, TextStyle.Small, 500, OnyxTheme.TextDimBrush));
        box.Children.Add(head);
        var v = Ui.Text(value, TextStyle.H2, 650, OnyxTheme.AccentBrightBrush, -0.02, numeric: true);
        v.HorizontalAlignment = HorizontalAlignment.Right;
        box.Children.Add(v);
        return box;
    }

    public static FitGrid Grid(double min, params UIElement[] children)
    {
        var grid = FitGrid.AutoFit(min, 18.4);
        foreach (var c in children) grid.Children.Add(c);
        return grid;
    }

    /// <summary>A red-bordered alert, for collection that is genuinely failing.</summary>
    public static Border Alert(string title, string body, string? detail = null)
    {
        var stack = new StackPanel();
        stack.Children.Add(Ui.Text(title, TextStyle.H2, 600, OnyxTheme.DangerBrush));
        var b = Ui.Text(body, TextStyle.Body, 400, OnyxTheme.TextBrush, wrap: true);
        b.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(b);
        if (detail is not null)
        {
            var d = Ui.Paragraph(detail, OnyxTheme.TextDimBrush);
            d.Margin = new Thickness(0, 9, 0, 0);
            stack.Children.Add(d);
        }
        var alert = new Border
        {
            Padding = new Thickness(21, 18, 21, 18),
            CornerRadius = new CornerRadius(OnyxMetrics.Radius),
            BorderBrush = OnyxTheme.DangerBrush,
            BorderThickness = new Thickness(1),
            Background = OnyxTheme.DangerDimBrush,
            Margin = new Thickness(0, 0, 0, 18.4),
            Child = stack,
        };
        Ui.Rise(alert);
        return alert;
    }

    /// <summary>The centred "nothing here" message, with an optional action.</summary>
    public static StackPanel Empty(string title, string body, UIElement? action = null, string? code = null)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(16, 64, 16, 64), MaxWidth = 620 };
        var h = Ui.Text(title, TextStyle.H1, 600, spacing: -0.02);
        h.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(h);
        var p = Ui.Text(body, TextStyle.Body, 400, OnyxTheme.TextDimBrush, wrap: true);
        p.TextAlignment = TextAlignment.Center;
        p.Margin = new Thickness(0, 13, 0, 22);
        stack.Children.Add(p);
        if (code is not null)
        {
            var pre = new Border
            {
                Background = OnyxTheme.SurfaceBrush,
                BorderBrush = OnyxTheme.BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(OnyxMetrics.RadiusSm),
                Padding = new Thickness(18, 14, 18, 14),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 22),
                Child = Ui.Mono(code),
            };
            stack.Children.Add(pre);
        }
        if (action is FrameworkElement a)
        {
            a.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(a);
        }
        return stack;
    }

    /// <summary>A short note under a chart, where a chart needs a second day to exist.</summary>
    public static TextBlock Note(string text)
    {
        var note = Ui.Text(text, TextStyle.Small, 400, OnyxTheme.TextDimBrush, wrap: true);
        note.LineHeight = 23;
        return note;
    }

    /// <summary>A mono cell (dates in the run table, recorded paths).</summary>
    public static TextBlock MonoCell(string text, Brush? brush = null) => Ui.Mono(text, brush ?? OnyxTheme.TextBrush);
}
