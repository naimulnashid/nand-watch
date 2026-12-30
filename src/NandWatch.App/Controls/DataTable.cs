using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NandWatch.App.Theme;
using NandWatch.Core.View;

namespace NandWatch.App.Controls;

/// <summary>
/// A column: its header, an optional info tip, a width, which side it aligns
/// to (text left, figures right, by default the first column only is left),
/// for a sortable column the click and whether it is the sorted one, and whether
/// it takes the spare width (the first column does when none says so). One with a
/// <c>Hide</c> steps aside while the columns do not all fit, 1 first.
/// </summary>
public sealed record Column(string Header, (string Label, string Text)? Tip = null, double? Width = null, bool? Left = null,
    Action? OnSort = null, string? SortMark = null, bool Star = false, int Hide = 0)
{
    public bool IsLeft(int index) => Left ?? index == 0;

    /// <summary>A column that sorts: <paramref name="numeric"/> ones (figures, dates) start largest first, names A to Z.</summary>
    public static Column Sorted(string header, string key, Sort sort, Action<Sort> set, bool numeric = true,
        bool? left = null, bool star = false, (string Label, string Text)? tip = null, int hide = 0) =>
        new(header, tip, Left: left, OnSort: () => set(sort.Next(key, numeric)), SortMark: sort.Key == key ? sort.Mark : null, Star: star, Hide: hide);
}

/// <summary>
/// A data table in the dashboard's style: small uppercase headers, figures
/// right-aligned in tabular digits, rows ruled faintly and lit on hover, and a
/// footer row ruled a shade brighter. It never scrolls sideways: it takes
/// its panel's width, and one column - the first, holding a name, or the one marked Star -
/// gives up the space, its text trimmed to an ellipsis. A cell whose text can
/// be trimmed should carry its full text as a tooltip.
/// </summary>
public sealed class DataTable
{
    /// <summary>Vertical padding of a body cell.</summary>
    public double RowPadding { get; init; } = 13;
    private readonly Grid _grid = new();
    private readonly OnyxTableFit _fit;
    private readonly List<Column> _columns;
    private int _row;
    private Border? _lastWash;

    public DataTable(IReadOnlyList<Column> columns)
    {
        _columns = columns.ToList();
        var star = Math.Max(0, _columns.FindIndex(c => c.Star));
        for (var i = 0; i < _columns.Count; i++)
        {
            _grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = _columns[i].Width is { } w ? new GridLength(w) : i == star ? new GridLength(1, GridUnitType.Star) : GridLength.Auto,
            });
        }
        AddHeader();
        _fit = new OnyxTableFit(_grid, star, [.. _columns.Select((c, i) => (c.Hide, i)).Where(c => c.Hide > 0).OrderBy(c => c.Hide).Select(c => c.i)]);
    }

    private void AddHeader()
    {
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < _columns.Count; i++)
        {
            var column = _columns[i];
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = column.IsLeft(i) ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var caps = Ui.Caps(column.Header, column.SortMark is not null ? OnyxTheme.AccentBrightBrush : null);
            caps.IsTextSelectionEnabled = false;
            // A header can be a drive's name, which must not push the others out.
            caps.MaxWidth = 160;
            caps.TextTrimming = TextTrimming.CharacterEllipsis;
            caps.IsTextTrimmedChanged += (t, _) => Ui.SetTip(t, column.Header);
            head.Children.Add(caps);
            if (column.SortMark is { } mark) head.Children.Add(Ui.Text(mark, TextStyle.Label, 600, OnyxTheme.AccentBrightBrush, selectable: false));
            UIElement headContent = head;
            if (column.OnSort is { } sort)
            {
                // A button, so the sort is reachable by keyboard as well as mouse.
                var button = new Button
                {
                    Content = head,
                    Padding = new Thickness(0),
                    MinWidth = 0,
                    MinHeight = 0,
                    Background = OnyxTheme.TransparentBrush,
                    BorderThickness = new Thickness(0),
                    HorizontalAlignment = head.HorizontalAlignment,
                };
                button.Resources["ButtonBackgroundPointerOver"] = OnyxTheme.TransparentBrush;
                button.Resources["ButtonBackgroundPressed"] = OnyxTheme.TransparentBrush;
                button.PointerEntered += (_, _) => caps.Foreground = OnyxTheme.TextBrush;
                button.PointerExited += (_, _) => caps.Foreground = column.SortMark is not null ? OnyxTheme.AccentBrightBrush : OnyxTheme.TextFaintBrush;
                button.Click += (_, _) => sort();
                OnyxCursor.Hand(button);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"Sort by {column.Header}");
                if (column.SortMark is { } way) Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(button, way == "↓" ? "Sorted, largest first" : "Sorted, smallest first");
                headContent = button;
            }
            // Beside the sort button, never in it: the tip is a button of its own.
            if (column.Tip is { } tip)
            {
                var both = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = head.HorizontalAlignment };
                both.Children.Add(headContent);
                both.Children.Add(Ui.InfoTip(tip.Label, tip.Text));
                headContent = both;
            }
            var cell = new Border
            {
                Padding = new Thickness(14, 11, 14, 11),
                BorderBrush = OnyxTheme.BorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = headContent,
            };
            Grid.SetColumn(cell, i);
            Grid.SetRow(cell, 0);
            _grid.Children.Add(cell);
        }
        _row = 1;
    }

    /// <summary>A plain text cell, in the body style as every table cell is.</summary>
    public static TextBlock Cell(string text, Brush? brush = null, int weight = 400, bool numeric = true) =>
        Ui.Text(text, TextStyle.Body, weight, brush ?? OnyxTheme.TextBrush, numeric: numeric);

    public void AddRow(IReadOnlyList<UIElement?> cells, bool separatorAbove = false)
    {
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var row = _row++;

        // The hover wash spans the row, behind its cells.
        var wash = new Border
        {
            Background = OnyxTheme.TransparentBrush,
            BorderBrush = OnyxTheme.BorderBrush,
            BorderThickness = new Thickness(0, separatorAbove ? 1 : 0, 0, 1),
        };
        if (separatorAbove) wash.BorderBrush = OnyxTheme.BorderStrongBrush;
        Grid.SetRow(wash, row);
        Grid.SetColumnSpan(wash, _columns.Count);
        _grid.Children.Add(wash);
        _lastWash = wash;
        // Faint text is too weak on the hover fill, so a lit row steps it up.
        var faint = cells.SelectMany(FaintText).ToList();
        void Lit(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            wash.Background = OnyxTheme.HoverFillBrush;
            foreach (var text in faint) text.Foreground = OnyxTheme.TextDimBrush;
        }
        void Unlit(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            wash.Background = OnyxTheme.TransparentBrush;
            foreach (var text in faint) text.Foreground = OnyxTheme.TextFaintBrush;
        }
        wash.PointerEntered += Lit;
        wash.PointerExited += Unlit;

        for (var i = 0; i < cells.Count && i < _columns.Count; i++)
        {
            if (cells[i] is not FrameworkElement content) continue;
            // A cell tagged "stretch" (a share bar) fills its column instead.
            if (content.Tag as string != "stretch")
                content.HorizontalAlignment = _columns[i].IsLeft(i) ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            content.VerticalAlignment = VerticalAlignment.Center;
            content.Margin = new Thickness(14, RowPadding, 14, RowPadding);
            // Cells stay hit-testable (a swatch carries a tooltip), so they
            // light the row too.
            content.PointerEntered += Lit;
            content.PointerExited += Unlit;
            Grid.SetColumn(content, i);
            Grid.SetRow(content, row);
            _grid.Children.Add(content);
        }
    }

    private static IEnumerable<TextBlock> FaintText(UIElement? cell) => cell switch
    {
        TextBlock text when Equals(text.Foreground, OnyxTheme.TextFaintBrush) => [text],
        Panel panel => panel.Children.SelectMany(FaintText),
        Border border => FaintText(border.Child),
        _ => [],
    };

    public int RowCount => _row - 1;

    /// <summary>
    /// The table, at its panel's width. Not in a ScrollViewer: one offers its
    /// content infinite width, so the star column grew to the longest name and
    /// a single long one put a scroll bar under the whole table.
    /// </summary>
    public OnyxTableFit Build() => _fit;

    /// <summary>
    /// The table for a pager to sit under: without the rule below its last
    /// row, because the pager draws that line itself and two would show.
    /// </summary>
    public OnyxTableFit BuildAbovePager()
    {
        if (_lastWash is { } last) last.BorderThickness = new Thickness(0, last.BorderThickness.Top, 0, 0);
        return _fit;
    }
}
