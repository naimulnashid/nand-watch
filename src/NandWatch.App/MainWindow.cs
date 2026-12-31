using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NandWatch.App.Controls;
using NandWatch.App.State;
using NandWatch.App.Theme;
using NandWatch.App.Views;
using NandWatch.Core;
using NandWatch.Core.View;
using Windows.Graphics;

namespace NandWatch.App;

/// <summary>
/// The shell: title bar, the top bar, and the page area, built in code (there
/// is no MainWindow.xaml; see the project file). Screen Time's window, with
/// its tabs, zoom, theme and capture hooks; the drives replace the apps.
/// </summary>
public sealed class MainWindow : Window
{
    private readonly AppState _state;
    private readonly UiSettings _settings;
    private readonly Action _exit;
    private readonly PageContext _ctx;
    private readonly Grid Root = new();

    private readonly Dictionary<PageKind, Button> _tabs = [];
    private readonly OnyxSyncButton _sync;
    private readonly ScrollViewer _scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ContentControl _pageHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false };
    private Grid _frame = null!;
    private OnyxTopBar _topBar = null!;
    private readonly TextBlock _readings = Ui.Text("", TextStyle.Small, 400, OnyxTheme.TextDimBrush, numeric: true, selectable: false);
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _readingsTimer;

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _stallTimer;

    private Route _route = new(PageKind.Overview);
    /// <summary>The part of the next page to stand at, instead of its top.</summary>
    private string? _section;
    private IPage? _page;
    private int _buildToken;
    private bool _syncing;

    public MainWindow(AppState state, UiSettings settings, Action exit)
    {
        _state = state;
        _settings = settings;
        _exit = exit;
        Content = Root;
        _ctx = new PageContext { State = state, Navigate = Navigate, Drive = settings.Drive, OpenDrive = (id, section) => SelectDrive(id, section, overview: true), Redraw = () => Rebuild(keepScroll: true), SyncNow = SyncNowAsync, Window = this };
        _sync = BuildSyncButton();

        Zoom.Set(settings.Zoom);
        Zoom.Changed += OnZoomChanged;
        // A chart's tooltip is a popup outside the zoomed page: it scales itself by this.
        OnyxTheme.PopupScale = () => Zoom.Level;
        // Before anything is built, so the first frame is already the right theme.
        OnyxTheme.Apply(ResolveTheme(settings.Theme));
        _systemColors.ColorValuesChanged += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (_settings.Theme == "system") OnyxTheme.Apply(ResolveTheme("system"));
        });
        OnyxTheme.Changed += OnThemeChanged;
        ConfigureWindow();
        BuildShell();
        Root.RequestedTheme = OnyxTheme.IsLight ? ElementTheme.Light : ElementTheme.Dark;

        state.Changed += () =>
        {
            KeepDrive();
            UpdateSidebar();
            UpdateChrome();
            Rebuild(keepScroll: true);
        };
        UpdateChrome();

        // Closing ends this process. With the tray on, the tray process stays
        // (see State/TrayProcess); without it, nothing does.
        state.Watch(DispatcherQueue);
        _stallTimer = DispatcherQueue.CreateTimer();
        // On a clock only, never on opening: the app's own first read lands
        // first, and a PC that was simply off for days has not stalled.
        _stallTimer.Interval = TimeSpan.FromMinutes(10);
        _stallTimer.Tick += (_, _) => Stall.Check(_state.LastOk);
        _stallTimer.Start();
        // "The next at" passes, and midnight makes a reading yesterday's, with nothing new in the history.
        _readingsTimer = DispatcherQueue.CreateTimer();
        _readingsTimer.Interval = TimeSpan.FromMinutes(1);
        _readingsTimer.Tick += (_, _) => ShowReadings();
        _readingsTimer.Start();
    }

    /// <summary>When the drives were last read and when they are next, beside Sync now on every page.</summary>
    private void ShowReadings()
    {
        var now = DateTimeOffset.UtcNow;
        _readings.Text = _state.LastReading is { } last
            ? $"Last reading {Format.When(last, now, TimeZoneInfo.Local)} · {(_state.Scheduled ? $"next at {OverviewPage.NextRun(now):HH:mm}" : "hourly readings are off")}"
            : "";
    }

    /// <summary>Raised when "Keep in the tray when closed" was changed: the tray is another process, started or told by the app.</summary>
    public event Action? TrayChoiceChanged;

    /// <summary>Exit, from the Settings menu: the tray process goes too.</summary>
    private void Exit() => _exit();

    /* ------------------------------------------------------------- Window */

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /* -------------------------------------------------------------- Theme */

    private readonly global::Windows.UI.ViewManagement.UISettings _systemColors = new();

    /// <summary>Whether a theme choice means light, reading Windows' app mode for "system".</summary>
    private bool ResolveTheme(string choice) => choice switch
    {
        "light" => true,
        "system" => _systemColors.GetColorValue(global::Windows.UI.ViewManagement.UIColorType.Background) is { R: > 128 },
        _ => false,
    };

    private void SetTheme(string choice)
    {
        _settings.Theme = choice;
        UiSettings.Change(s => s.Theme = choice);
        OnyxTheme.Apply(ResolveTheme(choice));
        // The tray's menu follows the app's theme.
        TrayLink.Send("settings");
    }

    /// <summary>
    /// The shared brushes have already been retinted (OnyxTheme.Apply); what is
    /// left is what baked a colour in when it was built: the caption buttons,
    /// the controls' own theme, the page's charts. So the page is rebuilt.
    /// </summary>
    private void OnThemeChanged()
    {
        Root.RequestedTheme = OnyxTheme.IsLight ? ElementTheme.Light : ElementTheme.Dark;
        PaintCaptionButtons();
        UpdateChrome();
        Rebuild(keepScroll: true);
    }

    private void PaintCaptionButtons() => OnyxFrame.PaintCaption(AppWindow);

    private void ConfigureWindow()
    {
        ExtendsContentIntoTitleBar = true;
        PaintCaptionButtons();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        AppWindow.Title = "NAND Watch";

        // A restored size for when the user un-maximises: 1440 x 960 at the
        // display's scale, never larger than its work area.
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min((int)(1440 * scale), area.Width - 40);
        var height = Math.Min((int)(960 * scale), area.Height - 40);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(760 * scale);
            presenter.PreferredMinimumHeight = (int)(520 * scale);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    /// <summary>
    /// Brings the window forward: asked for again while already open (the
    /// tray icon, a toast's click, a second launch). Activate alone leaves it
    /// behind whatever is in front when the request came from another process.
    /// </summary>
    public void ShowAndActivate()
    {
        AppWindow.Show();
        Maximize();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    /// <summary>The window always opens maximised, as the siblings' do.</summary>
    public void OpenMaximized()
    {
        Maximize();
        Activate();
        Rebuild(keepScroll: false);
    }

    private void Maximize()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State != OverlappedPresenterState.Maximized) presenter.Maximize();
    }

    /// <summary>
    /// A reading when the app opens (the owner's decision, 2026-10-24): the
    /// window shows what the history holds at once, then this run's reading
    /// lands and the page refreshes in place.
    /// </summary>
    public async Task ReadOnOpenAsync()
    {
        try
        {
            await _state.ReloadAsync();
            if (_state.DataDir is not null && Environment.GetEnvironmentVariable("NANDWATCH_DEBUG_VIEW") is not { Length: > 0 })
                await _state.CollectAsync("app", backup: false);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            // Without a first read no page is coming: say why instead of
            // leaving the skeleton up. The next change to the history tries again.
            if (!_state.Loaded) _pageHost.Content = RenderError(ex);
        }
        // Again here: on a first run the live folder exists only after this read.
        _state.Watch(DispatcherQueue);
    }

    /* -------------------------------------------------------------- Shell */

    private ZoomBox _zoomBox = null!;

    private void BuildShell()
    {
        Root.Background = OnyxTheme.CanvasBrush;
        Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(OnyxFrame.TitleBarHeight) });
        Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Title bar: draggable, the app's mark and name, room for the caption buttons.
        var titleBar = OnyxFrame.TitleBar("NAND Watch", new Image { Width = 16, Height = 16, Source = new BitmapImage(new Uri("ms-appx:///Assets/app-icon.png")) });
        Root.Children.Add(titleBar);
        SetTitleBar(titleBar);

        var main = new Grid();
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        // The sidebar says which drive, the top bar which page (rulebook: ui, "Navigation").
        _frame = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        var shell = new Grid();
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _sidebar = BuildSidebar();
        shell.Children.Add(_sidebar);
        Grid.SetColumn(main, 1);
        shell.Children.Add(main);
        // The shell's own width, so page zoom counts as a narrower window.
        shell.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < SidebarNeeds;
            if (narrow == _narrow) return;
            _narrow = narrow;
            _openWhileNarrow = false;
            _side.Fold(SidebarFolded, animate: false);
        };
        // Everything below the title bar zooms, as a browser zooms the page and
        // not its own chrome. See Controls/ZoomBox.
        _zoomBox = new ZoomBox(shell) { Zoom = Zoom.Level };
        Grid.SetRow(_zoomBox, 1);
        Root.Children.Add(_zoomBox);
        Root.Children.Add(ZoomIndicator());

        _topBar = BuildTopBar();
        main.Children.Add(_topBar);

        // content-max counts the gutters (rulebook: ui, "Layout").
        var column = new StackPanel { MaxWidth = OnyxMetrics.ContentMax, Padding = new Thickness(OnyxMetrics.GutterPage, 48, OnyxMetrics.GutterPage, 40) };
        column.Children.Add(_pageHost);
        column.Children.Add(Footer());
        // The frame is pinned to the viewport's width and the column centres in
        // it: a ScrollViewer centres a MaxWidth column by its DESIRED width.
        // OnyxSidebar sets that width, as it moves the page when it folds.
        _frame.Children.Add(column);
        _scroller.Content = _frame;
        // Behind the page, a surface for the light theme's card shadows to fall
        // on (see Ui.ShadowReceiver): the page's own ancestors cannot receive.
        var shadowReceiver = new Grid { Background = OnyxTheme.CanvasBrush };
        Grid.SetRow(shadowReceiver, 1);
        main.Children.Add(shadowReceiver);
        Ui.ShadowReceiver = shadowReceiver;
        Grid.SetRow(_scroller, 1);
        main.Children.Add(_scroller);

        AddKeys();
    }

    private void AddKeys()
    {
        // F5 re-reads the history, as a browser reloads.
        var f5 = new KeyboardAccelerator { Key = global::Windows.System.VirtualKey.F5 };
        f5.Invoked += (sender, e) =>
        {
            e.Handled = true;
            _ = _state.ReloadAsync();
        };
        Root.KeyboardAccelerators.Add(f5);

        // Backspace follows the page's back button, as a browser's once did. A
        // KeyDown handler rather than an accelerator, and never while a text
        // field has focus, so the pager's page box still deletes. The siblings' handler.
        Root.KeyDown += (_, e) =>
        {
            if (e.Key != global::Windows.System.VirtualKey.Back || _page?.Back is not { } back) return;
            if (FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox or PasswordBox or RichEditBox or NumberBox or AutoSuggestBox) return;
            e.Handled = true;
            Navigate(back);
        };
        var altLeft = new KeyboardAccelerator { Key = global::Windows.System.VirtualKey.Left, Modifiers = global::Windows.System.VirtualKeyModifiers.Menu };
        altLeft.Invoked += (_, e) =>
        {
            if (_page?.Back is not { } back) return;
            e.Handled = true;
            Navigate(back);
        };
        Root.KeyboardAccelerators.Add(altLeft);

        // Alt+1 to Alt+9: the sidebar's rows, top to bottom. Read when pressed: a drive can be added.
        for (var i = 0; i < 9; i++)
        {
            var at = i;
            var key = new KeyboardAccelerator { Key = global::Windows.System.VirtualKey.Number1 + i, Modifiers = global::Windows.System.VirtualKeyModifiers.Menu };
            key.Invoked += (_, e) =>
            {
                if (_state.Drives.Count < 2 || at > _state.Drives.Count) return;
                e.Handled = true;
                SelectDrive(at == 0 ? null : _state.Drives[at - 1].Id);
            };
            Root.KeyboardAccelerators.Add(key);
        }

        // "/" and Ctrl+F go to the page's search box, where it has one (Apps):
        // Data Usage's. "/" by the character, not the key, so it works on any
        // layout, and never while a field has focus.
        Root.CharacterReceived += (_, e) =>
        {
            if (e.Character != '/' || FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox or PasswordBox or RichEditBox or NumberBox or AutoSuggestBox) return;
            if (_page?.FocusSearch() == true) e.Handled = true;
        };
        var find = new KeyboardAccelerator { Key = global::Windows.System.VirtualKey.F, Modifiers = global::Windows.System.VirtualKeyModifiers.Control };
        find.Invoked += (_, e) => e.Handled = _page?.FocusSearch() == true;
        Root.KeyboardAccelerators.Add(find);

        // Page zoom, with a browser's keys: Ctrl with =/+ (and Shift, which "+"
        // needs on most layouts), the numpad's + and -, and 0 to reset.
        const global::Windows.System.VirtualKey Plus = (global::Windows.System.VirtualKey)0xBB, Minus = (global::Windows.System.VirtualKey)0xBD;
        void ZoomKey(global::Windows.System.VirtualKey key, Func<bool> action, bool shift = false)
        {
            var accelerator = new KeyboardAccelerator
            {
                Key = key,
                Modifiers = global::Windows.System.VirtualKeyModifiers.Control | (shift ? global::Windows.System.VirtualKeyModifiers.Shift : 0),
            };
            accelerator.Invoked += (_, e) =>
            {
                e.Handled = true;
                action();
            };
            Root.KeyboardAccelerators.Add(accelerator);
        }
        ZoomKey(Plus, Zoom.In);
        ZoomKey(Plus, Zoom.In, shift: true);
        ZoomKey(global::Windows.System.VirtualKey.Add, Zoom.In);
        ZoomKey(Minus, Zoom.Out);
        ZoomKey(global::Windows.System.VirtualKey.Subtract, Zoom.Out);
        ZoomKey(global::Windows.System.VirtualKey.Number0, Zoom.Reset);
        ZoomKey(global::Windows.System.VirtualKey.NumberPad0, Zoom.Reset);
        // Ctrl+wheel. handledEventsToo: the scroller marks wheel events handled.
        Root.AddHandler(UIElement.PointerWheelChangedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
        {
            // KeyModifiers was seen to arrive empty with Ctrl held, so the key's
            // own state is checked too.
            var ctrl = e.KeyModifiers.HasFlag(global::Windows.System.VirtualKeyModifiers.Control)
                || Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(global::Windows.System.VirtualKey.Control)
                    .HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (!ctrl) return;
            var delta = e.GetCurrentPoint(Root).Properties.MouseWheelDelta;
            if (delta > 0) Zoom.In();
            else if (delta < 0) Zoom.Out();
            e.Handled = true;
        }), handledEventsToo: true);
        // WinUI shows a root accelerator's key as a tooltip over any spot without
        // one of its own - "F5" floated over the title bar. The keys still work.
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    private static Border Footer() => OnyxFrame.Footer(
        "Local only · no telemetry, no outbound requests · reads drives, never writes to them",
        $"© {DateTime.Now.Year} Naimul Nashid · v{typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}");

    /* ------------------------------------------------------------ Sidebar */

    private Border _sidebar = null!;
    private OnyxSidebar _side = null!;
    private readonly StackPanel _drives = new() { Spacing = 4 };

    /// <summary>Below this width the open sidebar leaves the page too little room, so it folds to its icons.</summary>
    private const double SidebarNeeds = 1000;
    private bool _narrow, _openWhileNarrow;

    private bool SidebarFolded => _narrow ? !_openWhileNarrow : _settings.SidebarCollapsed;

    private Border BuildSidebar()
    {
        var stack = new StackPanel { Padding = new Thickness(10, 12, 10, 10) };
        var bar = new Border
        {
            Background = OnyxTheme.SurfaceBrush,
            BorderBrush = OnyxTheme.BorderBrush,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = stack,
            Visibility = Visibility.Collapsed,
        };
        _side = new OnyxSidebar(bar, _scroller, _frame, SidebarFolded);
        var icon = new Image { Width = 24, Height = 24, Source = new BitmapImage(new Uri("ms-appx:///Assets/app-icon.png")) };
        stack.Children.Add(_side.Head("NAND Watch", icon, () =>
        {
            // In a narrow window it opens for now; the remembered choice is a wide window's.
            if (_narrow) _openWhileNarrow = !_openWhileNarrow;
            else
            {
                var folded = _settings.SidebarCollapsed = !_settings.SidebarCollapsed;
                UiSettings.Change(s => s.SidebarCollapsed = folded);
            }
            _side.Fold(SidebarFolded);
        }));
        stack.Children.Add(_drives);
        return bar;
    }

    /// <summary>One row for all the drives and one for each. With a single drive there is nothing to choose, and no bar.</summary>
    private void UpdateSidebar()
    {
        var drives = _state.Drives;
        _sidebar.Visibility = drives.Count > 1 && _state.DataDir is not null ? Visibility.Visible : Visibility.Collapsed;
        _side.Clear();
        OnyxFocus.Keep(_drives, () =>
        {
            _drives.Children.Clear();
            _drives.Children.Add(DriveRow(null, "All drives", $"{drives.Count} drives", LineIcon.Layers, null));
            foreach (var d in drives) _drives.Children.Add(DriveRow(d.Id, d.Letters.Length > 0 ? d.Letters : d.Title, d.Letters.Length > 0 ? d.Title : "No volume", LineIcon.MemoryStick, d));
        });
    }

    private Button DriveRow(long? id, string label, string caption, string icon, DriveEntry? drive)
    {
        var active = id == _ctx.Drive;
        var ink = active ? OnyxTheme.AccentBrightBrush : OnyxTheme.TextDimBrush;
        // Built the same open or folded, so folding moves nothing but the bar's edge (OnyxSidebar).
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11 };
        var mark = LineIcon.Of(icon, ink, 20, 1.75);
        mark.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(mark);
        var problem = drive is { Kind: Ui.BadgeKind.Bad or Ui.BadgeKind.Caution } ? drive : null;
        var name = Ui.Text(label, TextStyle.Small, 600, ink, -0.01, selectable: false);
        var under = Ui.Text(caption, TextStyle.Caption, 400, active ? OnyxTheme.AccentBrightBrush : OnyxTheme.TextFaintBrush, selectable: false);
        foreach (var text in new[] { name, under })
        {
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            // The words give the mark its room.
            text.MaxWidth = problem is null ? 160 : 132;
        }
        row.Children.Add(_side.Words(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, under } }));
        var content = new Grid { Children = { row } };
        if (problem is not null)
        {
            FontIcon Warn(double size) => new()
            {
                Glyph = "\uE7BA",
                FontSize = size,
                Foreground = problem.Kind == Ui.BadgeKind.Bad ? OnyxTheme.DangerBrush : OnyxTheme.WarningBrush,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            content.Children.Add(_side.Words(Warn(15)));
            var corner = Warn(11);
            corner.VerticalAlignment = VerticalAlignment.Top;
            corner.Margin = new Thickness(0, -5, -9, 0);
            content.Children.Add(_side.FoldedMark(corner));
        }
        var button = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 9, 10, 9),
            CornerRadius = new CornerRadius(OnyxMetrics.RadiusSm),
            BorderThickness = new Thickness(1),
            Background = active ? OnyxTheme.AccentDimBrush : OnyxTheme.TransparentBrush,
            BorderBrush = active ? OnyxTheme.AccentGlowBrush : OnyxTheme.TransparentBrush,
        };
        button.Resources["ButtonBackgroundPointerOver"] = active ? OnyxTheme.AccentDimBrush : OnyxTheme.HoverFillBrush;
        button.Resources["ButtonBackgroundPressed"] = active ? OnyxTheme.AccentDimBrush : OnyxTheme.HoverFillBrush;
        if (!active)
        {
            // Faint text is too weak on the hover fill.
            button.PointerEntered += (_, _) => under.Foreground = OnyxTheme.TextDimBrush;
            button.PointerExited += (_, _) => under.Foreground = OnyxTheme.TextFaintBrush;
        }
        var says = $"{label}, {caption}{(problem is null ? "" : $", {problem.Status}")}";
        Ui.SetTip(button, says);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, says);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(button, $"scope-{id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "all"}");
        button.Click += (_, _) => SelectDrive(id);
        return OnyxCursor.Hand(button);
    }

    /// <summary>A drive no longer in the history is let go, and a single one is always the choice.</summary>
    private void KeepDrive()
    {
        var drives = _state.Drives;
        var keep = drives.Count == 1 ? drives[0].Id : drives.Any(d => d.Id == _ctx.Drive) ? _ctx.Drive : null;
        if (!_state.HasData || keep == _ctx.Drive) return;
        _ctx.Drive = keep;
        _page = null;
    }

    /// <summary>
    /// Every page follows the drive, so the tab stays; from Sync Status, which is about
    /// NAND Watch itself, and when it is the one already chosen, it leads to the Overview.
    /// </summary>
    private void SelectDrive(long? id, string? section = null, bool overview = false)
    {
        if (overview || id == _ctx.Drive || _route.Kind == PageKind.Sync) _route = new Route(PageKind.Overview);
        if (id != _ctx.Drive)
        {
            _ctx.Drive = _settings.Drive = id;
            UiSettings.Change(s => s.Drive = id);
        }
        _section = section;
        _page = null;
        UpdateSidebar();
        UpdateChrome();
        Rebuild(keepScroll: false);
    }

    /* ------------------------------------------------------------ Top bar */

    private OnyxTopBar BuildTopBar()
    {
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (kind, label) in new[] { (PageKind.Overview, "Overview"), (PageKind.Apps, "Apps"), (PageKind.Events, "Events"), (PageKind.Sync, "Sync Status") })
        {
            var target = kind;
            _tabs[kind] = OnyxTopBar.Tab(label, () => Navigate(new Route(target)));
            nav.Children.Add(_tabs[kind]);
        }
        return new OnyxTopBar(nav, SettingsButton(), SetTheme, _sync, _readings);
    }

    private OnyxSyncButton BuildSyncButton()
    {
        var button = new OnyxSyncButton("Sync now", "Sync now: read every drive and write the backup", () => _ = SyncNowAsync());
        ToolTipService.SetToolTip(button, Ui.TipContent("Read every drive now, as the hourly task does, and write the backup. It takes well under a second."));
        return button;
    }

    /// <summary>Sync now: one collector run in this process, with the backup.</summary>
    public async Task SyncNowAsync()
    {
        if (_syncing || _state.DataDir is null) return;
        _syncing = true;
        _sync.Busy("Reading…");
        var (result, missed) = await _state.SyncAsync();
        var ok = result is { ExitCode: 0 };
        _syncing = false;
        _sync.Done(!ok ? "Sync failed" : missed is null ? "Up to date" : "Partly read", ok);
        var detail = result is null ? "No data folder is set." : $"{result.Status}: {result.DrivesRead} drive(s), backup {result.Backup ?? "not due"}, {result.DurationMs} ms. {string.Join(" ", result.Notes)}";
        ToolTipService.SetToolTip(_sync, Ui.TipContent(detail));
        if (!ok) await Shell.ShowMessage(this, "Sync failed", detail);
        else if (missed is { TurnedOff: false }) await Shell.ShowMessage(this, "Not every drive was read in full", $"{missed.Text} Everything else was read.");
    }

    private readonly TextBlock _zoomText = Ui.Text("", TextStyle.Small, 600, OnyxTheme.TextBrush, numeric: true, selectable: false);
    private Border? _zoomPill;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _zoomTimer;

    /// <summary>The level, shown for a moment after it changes - as a browser's address bar does.</summary>
    private Border ZoomIndicator()
    {
        _zoomPill = new Border
        {
            Child = _zoomText,
            Padding = new Thickness(14, 7, 14, 7),
            CornerRadius = new CornerRadius(OnyxMetrics.RadiusSm),
            Background = OnyxTheme.PopoverBrush,
            BorderBrush = OnyxTheme.BorderStrongBrush,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 14, 0, 0),
            IsHitTestVisible = false,
            Opacity = 0,
            OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(180) },
        };
        Grid.SetRow(_zoomPill, 1);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(_zoomText, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        return _zoomPill;
    }

    private void OnZoomChanged()
    {
        _zoomBox.Zoom = Zoom.Level;
        _settings.Zoom = Zoom.Level;
        UiSettings.Change(s => s.Zoom = Zoom.Level);
        if (_zoomPill is null) return;
        _zoomText.Text = Zoom.Label;
        _zoomPill.Opacity = 1;
        if (_zoomTimer is null)
        {
            _zoomTimer = DispatcherQueue.CreateTimer();
            _zoomTimer.Interval = TimeSpan.FromMilliseconds(1300);
            _zoomTimer.IsRepeating = false;
            _zoomTimer.Tick += (_, _) => _zoomPill.Opacity = 0;
        }
        _zoomTimer.Stop();
        _zoomTimer.Start();
    }

    private Button SettingsButton()
    {
        var button = OnyxTopBar.IconButton("\uE713", "Settings");
        var flyout = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };

        // Theme: three choices, one checked. Dark by default; System follows Windows' app mode.
        var theme = new MenuFlyoutSubItem { Text = "Theme", Icon = new FontIcon { Glyph = "\uE790" } };
        var themeItems = new List<(RadioMenuFlyoutItem Item, string Value)>();
        foreach (var (label, value) in new[] { ("Dark", "dark"), ("Light", "light"), ("Use Windows setting", "system") })
        {
            var item = new RadioMenuFlyoutItem { Text = label, GroupName = "theme" };
            item.Click += (_, _) => SetTheme(value);
            theme.Items.Add(item);
            themeItems.Add((item, value));
        }
        flyout.Opening += (_, _) =>
        {
            foreach (var (item, value) in themeItems) item.IsChecked = _settings.Theme == value;
        };
        flyout.Items.Add(theme);
        flyout.Items.Add(new MenuFlyoutSeparator());

        // The zoom keys, findable. The shortcut text is shown, not bound: the
        // real accelerators live on the window.
        var zoomIn = new MenuFlyoutItem { Text = "Zoom in", KeyboardAcceleratorTextOverride = "Ctrl+Plus", Icon = new FontIcon { Glyph = "\uE8A3" } };
        zoomIn.Click += (_, _) => Zoom.In();
        var zoomOut = new MenuFlyoutItem { Text = "Zoom out", KeyboardAcceleratorTextOverride = "Ctrl+Minus", Icon = new FontIcon { Glyph = "\uE71F" } };
        zoomOut.Click += (_, _) => Zoom.Out();
        var zoomReset = new MenuFlyoutItem { KeyboardAcceleratorTextOverride = "Ctrl+0", Icon = new FontIcon { Glyph = "\uE71E" } };
        zoomReset.Click += (_, _) => Zoom.Reset();
        flyout.Opening += (_, _) => zoomReset.Text = $"Reset zoom ({Zoom.Label})";
        flyout.Items.Add(zoomIn);
        flyout.Items.Add(zoomOut);
        flyout.Items.Add(zoomReset);
        flyout.Items.Add(new MenuFlyoutSeparator());

        var data = new MenuFlyoutItem { Text = "Open data folder", Icon = new FontIcon { Glyph = "\uE8B7" } };
        data.Click += (_, _) => { if (_state.DataDir is { } d) Shell.OpenFolder(d); };
        flyout.Items.Add(data);
        var logs = new MenuFlyoutItem { Text = "Open collector logs", Icon = new FontIcon { Glyph = "\uE9F9" } };
        logs.Click += (_, _) => Shell.OpenFolder(AppPaths.LogsDir);
        flyout.Items.Add(logs);
        flyout.Items.Add(new MenuFlyoutSeparator());
        // Notifications and the tray. Collection never depends on either.
        // The same two toggles as the tray menu, in its words and its order.
        var notify = new ToggleMenuFlyoutItem { Text = UiSettings.NotifyLabel, Icon = new FontIcon { Glyph = "\uEA8F" } };
        notify.Click += (_, _) =>
        {
            var on = notify.IsChecked;
            _settings.Notify = on;
            UiSettings.Change(s => s.Notify = on);
            TrayLink.Send("settings");
        };
        var tray = new ToggleMenuFlyoutItem { Text = "Keep in the tray when closed", Icon = new FontIcon { Glyph = "\uE8A0" } };
        tray.Click += (_, _) =>
        {
            var on = tray.IsChecked;
            _settings.CloseToTray = on;
            UiSettings.Change(s => s.CloseToTray = on);
            TrayChoiceChanged?.Invoke();
        };
        var startup = new ToggleMenuFlyoutItem { Text = TrayMenu.StartAtLogin, Icon = new FontIcon { Glyph = "\uE768" } };
        startup.Click += (_, _) =>
        {
            try { StartupRegistration.Set(startup.IsChecked); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
            startup.IsChecked = StartupRegistration.IsEnabled;
            TrayLink.Send("settings");
        };
        flyout.Opening += (_, _) =>
        {
            // From the file: the tray menu may have changed it since.
            notify.IsChecked = _settings.Notify = UiSettings.Load().Notify;
            tray.IsChecked = _settings.CloseToTray;
            startup.IsChecked = StartupRegistration.IsEnabled;
        };
        flyout.Items.Add(tray);
        flyout.Items.Add(startup);
        flyout.Items.Add(notify);
        flyout.Items.Add(new MenuFlyoutSeparator());

        var exit = new MenuFlyoutItem { Text = "Exit", Icon = new FontIcon { Glyph = "\uE7E8" } };
        exit.Click += (_, _) => Exit();
        flyout.Items.Add(exit);

        button.Flyout = Ui.Menu(flyout);
        return button;
    }

    /* --------------------------------------------------------- Navigation */

    private void Navigate(Route route)
    {
        var same = route == _route;
        _route = route;
        if (!same) _page = null;
        UpdateChrome();
        Rebuild(keepScroll: same);
    }

    /// <summary>The skeleton of the page about to be built is already showing.</summary>
    private bool _skeletonUp;

    private IPage Create(Route route) => route.Kind switch
    {
        PageKind.Sync => new SyncPage(_ctx),
        PageKind.Apps => new AppsPage(_ctx),
        PageKind.App => new AppPage(_ctx, route.App ?? ""),
        PageKind.Events => new EventsPage(_ctx),
        _ => _ctx.Drive is { } drive ? new DrivePage(_ctx, drive) : new OverviewPage(_ctx),
    };

    /// <summary>
    /// Loads the page's data off the UI thread, then builds it. The previous
    /// page stays on screen meanwhile, so a refresh never flashes blank; a
    /// newer rebuild supersedes an older one still loading.
    /// </summary>
    private async void Rebuild(bool keepScroll)
    {
        var token = ++_buildToken;
        ShowReadings();
        var offset = _scroller.VerticalOffset;
        _topBar.Visibility = _state.DataDir is null ? Visibility.Collapsed : Visibility.Visible;

        if (_state.DataDir is null)
        {
            _pageHost.Content = Shell.Setup(_ctx, () =>
            {
                _state.Open();
                _ = ReadOnOpenAsync();
            });
            return;
        }
        var skeletonUp = _skeletonUp;
        _skeletonUp = false;
        if (!_state.Loaded)
        {
            // The history is still being read, and its Changed builds the page.
            _pageHost.Content = SkeletonFor(_route);
            _skeletonUp = true;
            return;
        }
        if (!_state.HasData)
        {
            _pageHost.Content = Shell.NoData(_ctx);
            return;
        }

        // A new page (navigation, or the first load) shows its skeleton while
        // its data loads; a refresh of the page already up keeps it on screen,
        // so a collection landing never flashes anything.
        var fresh = _page is null;
        var page = _page ??= Create(_route);
        if (Environment.GetEnvironmentVariable("NANDWATCH_DEBUG_SKELETON") == "1")
        {
            _pageHost.Content = SkeletonFor(_route);
            _scroller.UpdateLayout();
            ApplyDebugView();
            return;
        }
        if ((fresh && !skeletonUp) || _pageHost.Content is null) _pageHost.Content = SkeletonFor(_route);
        try
        {
            await Task.Run(page.Load);
            if (token != _buildToken) return;
            OnyxFocus.Keep(_pageHost, () => _pageHost.Content = page.Build());
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidOperationException)
        {
            if (token != _buildToken) return;
            _pageHost.Content = RenderError(ex);
        }

        _scroller.UpdateLayout();
        if (_section is { } name && page.Section(name) is { } part)
            _scroller.ChangeView(null, Math.Max(0, part.TransformToVisual(_frame).TransformPoint(default).Y - 20), null, disableAnimation: true);
        else _scroller.ChangeView(null, keepScroll ? offset : 0, null, disableAnimation: true);
        _section = null;
        ApplyDebugView();
    }

    /// <summary>The route's own page, built from stand-in data and turned into a skeleton.</summary>
    private UIElement SkeletonFor(Route route)
    {
        var page = Create(route);
        page.Placeholder();
        return page.Build() is FrameworkElement built ? Skeleton.Apply(built) : new Grid();
    }

    private static UIElement RenderError(Exception ex)
    {
        var detail = string.Join("\n", ex.ToString().Split('\n').Take(12));
        return Parts.Alert("This page could not be drawn", "Press F5 to try again.", detail);
    }

    private void UpdateChrome()
    {
        Title = "NAND Watch";
        foreach (var (kind, tab) in _tabs)
        {
            // An app's page belongs to Apps, which it opens from.
            var active = kind == (_route.Kind == PageKind.App ? PageKind.Apps : _route.Kind);
            OnyxTopBar.Mark(tab, active);
        }
    }

    /* ------------------------------------------------ Development captures */

    private bool _debugApplied;

    /// <summary>
    /// Development only: <c>NANDWATCH_DEBUG_VIEW=page,scroll</c> (a drive's
    /// page is <c>drive,id,scroll</c>, an app's <c>app,key,scroll</c>) opens a
    /// page at a scroll offset once its data is in, so scripts\Capture-Window.ps1
    /// can photograph any section. <c>NANDWATCH_DEBUG_FULLPAGE=width</c> then
    /// grows the window to the page's whole height for a full-page capture.
    /// </summary>
    private void ApplyDebugView()
    {
        if (_debugApplied || Environment.GetEnvironmentVariable("NANDWATCH_DEBUG_VIEW") is not { Length: > 0 } spec) return;
        var parts = spec.Split(',');
        var kind = Enum.TryParse<PageKind>(parts[0], true, out var k) ? k : PageKind.Overview;
        // "drive,id,scroll" is the Overview with that drive chosen.
        if (parts[0].Equals("drive", StringComparison.OrdinalIgnoreCase) && parts.Length > 2 && long.TryParse(parts[1], out var id) && id != _ctx.Drive)
        {
            _ctx.Drive = id;
            _page = null;
            UpdateSidebar();
            Rebuild(keepScroll: false);
            return;
        }
        var target = new Route(kind, kind == PageKind.App && parts.Length > 2 ? parts[1] : null);
        if (_route != target)
        {
            Navigate(target);
            return;
        }
        _debugApplied = true;
        // NANDWATCH_DEBUG_SWITCH_THEME=light|dark switches after the first
        // build, through the menu's own path, to photograph a live switch.
        if (Environment.GetEnvironmentVariable("NANDWATCH_DEBUG_SWITCH_THEME") is { Length: > 0 } theme)
        {
            SetTheme(theme);
            return;
        }
        var scroll = double.TryParse(parts[^1], out var s) ? s : 0;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            // Windows puts the keyboard's ring on the first tab when a key was the last thing pressed anywhere.
            if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Content.XamlRoot) is Control focused) focused.Focus(FocusState.Pointer);
            _scroller.UpdateLayout();
            _scroller.ChangeView(null, scroll, null, disableAnimation: true);
            if (Environment.GetEnvironmentVariable("NANDWATCH_DEBUG_FULLPAGE") is { Length: > 0 } width && double.TryParse(width, out var w)) FitWindowToPage(w);
        });
    }

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern IntPtr CallWindowProcW(IntPtr previous, IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    private WndProc? _unboundedProc;
    private IntPtr _previousProc;
    private int _fitPasses;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _fitTimer;

    /// <summary>
    /// Sizes the window to a width and the page's whole height. Windows caps a
    /// window at about the screen's size through WM_GETMINMAXINFO, so the cap is
    /// lifted first; re-measured until the page stops growing.
    /// </summary>
    private void FitWindowToPage(double widthDip)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (_unboundedProc is null)
        {
            _unboundedProc = (h, msg, w, l) =>
            {
                var result = CallWindowProcW(_previousProc, h, msg, w, l);
                if (msg == 0x0024) // WM_GETMINMAXINFO: ptMaxTrackSize is the fifth POINT.
                {
                    Marshal.WriteInt32(l, 32, 30000);
                    Marshal.WriteInt32(l, 36, 30000);
                }
                return result;
            };
            _previousProc = SetWindowLongPtr(hwnd, -4, Marshal.GetFunctionPointerForDelegate(_unboundedProc));
        }
        if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State != OverlappedPresenterState.Restored) presenter.Restore();

        var scale = GetDpiForWindow(hwnd) / 96.0;
        _scroller.UpdateLayout();
        var height = Root.ActualHeight - _scroller.ViewportHeight + _scroller.ExtentHeight;
        AppWindow.Move(new PointInt32(0, 0));
        AppWindow.ResizeClient(new SizeInt32((int)Math.Round(widthDip * scale), (int)Math.Ceiling(height * scale)));
        if (++_fitPasses >= 6) return;
        var timer = _fitTimer ??= DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(600);
        timer.IsRepeating = false;
        if (_fitPasses == 1)
        {
            timer.Tick += (_, _) =>
            {
                _scroller.UpdateLayout();
                if (_scroller.ExtentHeight > _scroller.ViewportHeight + 0.5 || Math.Abs(Root.ActualWidth - widthDip) > 0.5) FitWindowToPage(widthDip);
            };
        }
        timer.Start();
    }
}
