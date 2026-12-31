using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using NandWatch.App.Theme;

namespace NandWatch.App.Controls;

/// <summary>
/// A sidebar's head, its width and how it folds to its icons and back (rulebook:
/// components, "Sidebar"). The app builds the bar and its rows; this moves them.
/// </summary>
/// <remarks>
/// <para>Three things make it smooth, and an app that leaves one out feels
/// jarring:</para>
/// <para><b>The page is laid out once, before the bar moves</b>, at the width it
/// will end with. It is then drawn stretched to the room there is, so both its
/// edges go straight from where they were to where they stop. Laid out on every
/// frame, the charts turned 220 ms of motion into four or five frames; laid out
/// at the end, the bar pushed the page off the window's edge and it came back.</para>
/// <para><b>The icons stay where they are.</b> A row is left-aligned with the
/// same padding in both states, so that its icon is already centred in the
/// folded bar. Nothing is re-aligned and no row is built again.</para>
/// <para><b>The words fade, and their height goes with the width</b>, so a row
/// of two lines does not jump when they leave.</para>
/// </remarks>
public sealed class OnyxSidebar
{
    // The tokens dur-slow and ease.
    private static readonly TimeSpan Slow = TimeSpan.FromMilliseconds(250);
    // The words are gone before the bar's edge reaches them.
    private static readonly TimeSpan Fade = TimeSpan.FromMilliseconds(90);

    private readonly FrameworkElement _bar;
    private readonly ScrollViewer _scroller;
    private readonly Panel _frame;
    private readonly List<FrameworkElement> _words = [];
    private readonly List<FrameworkElement> _marks = [];
    // The head's icon and name, and the hamburger: built once, where the rows are built again.
    private FrameworkElement? _brand;
    private Button? _burger;
    private Storyboard? _story;
    // Where the page's cards start and how wide they are, at each end of the move. Inside the gutters,
    // which would stretch too and nudge the cards' far edge.
    private (double Bar, double Left, double Width) _from, _to;
    // How it is drawn now, against how it is laid out.
    private double _shift, _scale = 1;

    /// <param name="bar">The sidebar, in an Auto column.</param>
    /// <param name="scroller">The page's scroller, beside it.</param>
    /// <param name="frame">The scroller's content, aligned left, holding the page's column and nothing else. Its width, and the transform of the column's visual, are set here and nowhere else.</param>
    public OnyxSidebar(FrameworkElement bar, ScrollViewer scroller, Panel frame, bool folded)
    {
        (_bar, _scroller, _frame, Folded) = (bar, scroller, frame, folded);
        bar.Width = Target;
        scroller.SizeChanged += (_, e) =>
        {
            if (_story is null) frame.Width = e.NewSize.Width;
        };
        // Raised after the layout and before the frame is drawn, so the page never trails the bar.
        bar.SizeChanged += (_, _) =>
        {
            if (_story is not null) Stretch();
        };
    }

    public bool Folded { get; private set; }

    private double Target => Folded ? OnyxMetrics.SideWCollapsed : OnyxMetrics.SideW;

    /// <summary>
    /// The top of the bar: the hamburger, then the app's icon and name, which leave when it folds
    /// (owner, 2026-12-31). For a bar padded by 10 at its sides, which centres the hamburger folded, and by
    /// 12 at its top, which lines it up with the top bar beside it.
    /// </summary>
    /// <param name="icon">The app's own icon, 24 square.</param>
    /// <param name="toggle">The hamburger was pressed. The app keeps the choice and calls <see cref="Fold"/>.</param>
    public FrameworkElement Head(string name, FrameworkElement icon, Action toggle)
    {
        _burger = new Button
        {
            Width = 38,
            Height = 38,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(OnyxMetrics.RadiusSm),
            BorderThickness = new Thickness(1),
            Background = OnyxTheme.TransparentBrush,
            BorderBrush = OnyxTheme.TransparentBrush,
            Content = new FontIcon { Glyph = "\uE700", FontSize = 16, Foreground = OnyxTheme.TextDimBrush },
        };
        _burger.Resources["ButtonBackgroundPointerOver"] = OnyxTheme.HoverFillBrush;
        _burger.Resources["ButtonBackgroundPressed"] = OnyxTheme.HoverFillBrush;
        _burger.Resources["ButtonBorderBrushPointerOver"] = OnyxTheme.BorderStrongBrush;
        _burger.Click += (_, _) => toggle();
        LabelBurger();

        var title = OnyxText.Of(name, TextStyle.Body, OnyxTheme.TextBrush, 600, selectable: false);
        title.CharacterSpacing = -20;
        title.VerticalAlignment = VerticalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        _brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { icon, title } };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(1.5, 0, 0, 18),
            Children = { OnyxCursor.Hand(_burger), Words(_brand) },
        };
    }

    private void LabelBurger()
    {
        if (_burger is null) return;
        var label = Folded ? "Expand sidebar" : "Collapse sidebar";
        ToolTipService.SetToolTip(_burger, label);
        AutomationProperties.SetName(_burger, label);
    }

    /// <summary>Something shown only while the bar is open: a row's name, a heading.</summary>
    public T Words<T>(T element) where T : FrameworkElement
    {
        _words.Add(element);
        Rest(element, !Folded);
        return element;
    }

    /// <summary>Something shown only while it is folded: a warning on the icon's corner. It must take no room of its own.</summary>
    public T FoldedMark<T>(T element) where T : FrameworkElement
    {
        _marks.Add(element);
        Rest(element, Folded);
        return element;
    }

    /// <summary>Forgets the rows, before the app builds them again. The head stays.</summary>
    public void Clear()
    {
        _words.RemoveAll(w => w != _brand);
        _marks.Clear();
    }

    /// <param name="animate">True for the hamburger, false when the window's width decided it.</param>
    public void Fold(bool folded, bool animate = true)
    {
        if (folded == Folded) return;
        // A press in mid-motion turns round from where things are.
        var width = _bar.ActualWidth;
        var heights = _words.ToDictionary(w => w, w => w.Visibility == Visibility.Visible ? w.ActualHeight : 0);
        var opacities = _words.ToDictionary(w => w, w => w.Visibility == Visibility.Visible ? w.Opacity : 0);
        _story?.Stop();
        _story = null;
        Folded = folded;
        LabelBurger();

        if (!animate || !OnyxMotion.Enabled || width <= 0 || _bar.Visibility != Visibility.Visible)
        {
            Settle();
            return;
        }

        var story = new Storyboard();
        _bar.Width = width;
        LayOutPage(width);
        Add(story, _bar, "Width", width, Target, Slow, dependent: true);
        foreach (var words in _words)
        {
            var natural = Natural(words);
            var (from, to) = folded ? (heights[words], 0.0) : (heights[words], natural);
            words.Height = from;
            words.Opacity = opacities[words];
            Add(story, words, "Height", from, to, Slow, dependent: true);
            Add(story, words, "Opacity", opacities[words], folded ? 0 : 1, folded ? Fade : Slow, dependent: false);
        }
        // A mark goes at once when the bar opens, and comes when it has closed.
        foreach (var mark in _marks) Rest(mark, false);

        _story = story;
        Stretch();
        story.Completed += (_, _) =>
        {
            // Turned round, or built again, since.
            if (_story != story) return;
            story.Stop();
            _story = null;
            Settle();
        };
        // The charts draw themselves again after the layout. Begun before they have, the move is over
        // by the first frame anyone sees.
        var frames = 0;
        void Begin(object? sender, object e)
        {
            if (_story == story && ++frames < 3) return;
            CompositionTarget.Rendering -= Begin;
            if (_story == story) story.Begin();
        }
        CompositionTarget.Rendering += Begin;
    }

    /// <summary>Everything as it is between two moves, and the page laid out for it.</summary>
    private void Settle()
    {
        _bar.Width = Target;
        Draw(0, 1);
        foreach (var words in _words) Rest(words, !Folded);
        foreach (var mark in _marks) Rest(mark, Folded);
        // The scroller's own width follows the bar's, a layout pass later; its SizeChanged sets the frame.
        // At the end of a move the bar is already there, so nothing changes size and it is set here.
        if (_scroller.ActualWidth > 0) _frame.Width = _scroller.ActualWidth;
    }

    private const double Gutter = OnyxMetrics.GutterPage;

    private static double Inner(FrameworkElement page) => Math.Max(1, page.ActualWidth - 2 * Gutter);

    private FrameworkElement? Page => _frame.Children.Count > 0 ? (FrameworkElement)_frame.Children[0] : null;

    /// <summary>Gives the page the width it will end with, and notes where it was and where it goes.</summary>
    private void LayOutPage(double bar)
    {
        if (Page is not { } page || _scroller.ActualWidth <= 0) return;
        // As drawn now, which in mid-motion is not as laid out.
        _from = (bar, bar + page.ActualOffset.X + _shift + Gutter * _scale, Inner(page) * _scale);
        _frame.Width = Math.Max(0, _scroller.ActualWidth + bar - Target);
        _frame.UpdateLayout();
        _to = (Target, Target + page.ActualOffset.X + Gutter, Inner(page));
    }

    /// <summary>Draws the page where the bar's edge leaves it, between the two ends.</summary>
    private void Stretch()
    {
        if (Page is not { ActualWidth: > 0 } page) return;
        var bar = _bar.ActualWidth;
        var done = _to.Bar == _from.Bar ? 1 : Math.Clamp((bar - _from.Bar) / (_to.Bar - _from.Bar), 0, 1);
        var scale = (_from.Width + (_to.Width - _from.Width) * done) / Inner(page);
        Draw(_from.Left + (_to.Left - _from.Left) * done - bar - page.ActualOffset.X - Gutter * scale, scale);
    }

    /// <remarks>
    /// On the visual, behind XAML's back. A RenderTransform, or the element's own Scale, makes XAML draw
    /// every word again at each new width: 50 ms a frame, against 4.
    /// </remarks>
    private void Draw(double shift, double scale)
    {
        if (Page is not { } page) return;
        (_shift, _scale) = (shift, scale);
        ElementCompositionPreview.GetElementVisual(page).TransformMatrix =
            Matrix4x4.CreateScale((float)scale, 1, 1) * Matrix4x4.CreateTranslation((float)shift, 0, 0);
    }

    private static void Rest(FrameworkElement element, bool shown)
    {
        element.Height = double.NaN;
        element.Opacity = 1;
        element.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The height it takes when nothing holds it, without its margin.</summary>
    private static double Natural(FrameworkElement element)
    {
        element.Visibility = Visibility.Visible;
        element.Height = double.NaN;
        element.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Max(0, element.DesiredSize.Height - element.Margin.Top - element.Margin.Bottom);
    }

    private static void Add(Storyboard story, DependencyObject target, string property, double from, double to, TimeSpan time, bool dependent)
    {
        var frames = new DoubleAnimationUsingKeyFrames { EnableDependentAnimation = dependent };
        frames.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = from });
        frames.KeyFrames.Add(new SplineDoubleKeyFrame
        {
            KeyTime = KeyTime.FromTimeSpan(time),
            Value = to,
            KeySpline = new KeySpline { ControlPoint1 = new(0.22, 0.9), ControlPoint2 = new(0.3, 1) },
        });
        Storyboard.SetTarget(frames, target);
        Storyboard.SetTargetProperty(frames, property);
        story.Children.Add(frames);
    }
}
