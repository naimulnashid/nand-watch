using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using NandWatch.App.Theme;
using NandWatch.Core;
using NandWatch.Core.Apps;
using NandWatch.Core.Naming;

namespace NandWatch.App.Views;

/// <summary>
/// An app's name, colour, logo, whether Apps lists it, and which app it is
/// part of. An empty field goes back to what the app uses by itself, which its
/// placeholder shows. Nothing is changed until Save.
/// </summary>
public static class AppDialog
{
    public static string LogoFolder(PageContext ctx) => Path.Combine(ctx.State.DataDir!, "logos");

    /// <summary>The key of the app to show next (another one after a merge), or null when nothing was saved.</summary>
    public static async Task<string?> Show(PageContext ctx, AppInfo app, IReadOnlyList<AppUse> others, string color, bool ownLogo)
    {
        if (ctx.State.DataDir is not { } dataDir || ctx.Window.Content?.XamlRoot is null) return null;
        var body = new StackPanel { Width = 420, Spacing = 8 };
        void Label(string text)
        {
            var label = Ui.Text(text, TextStyle.Small, 500, OnyxTheme.TextDimBrush);
            if (body.Children.Count > 0) label.Margin = new Thickness(0, 10, 0, 0);
            body.Children.Add(label);
        }

        Label("Name");
        var name = Ui.Field("Name", app.Name == app.BaseName ? "" : app.Name, app.BaseName);
        name.MaxLength = AppSettings.LongestName;
        body.Children.Add(name);

        Label("Colour");
        var hex = Ui.Field("Colour", app.Color ?? "", color);
        hex.MaxLength = 7;
        var swatch = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(4) };
        void Paint() => swatch.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(OnyxTheme.Parse(AppColors.TryParse(hex.Text, out _) ? hex.Text : color) ?? OnyxTheme.SeriesOtherColor);
        Paint();
        var pick = Ui.Button(swatch, padding: new Thickness(10));
        AutomationProperties.SetName(pick, "Pick a colour");
        Ui.SetTip(pick, "Pick a colour");
        var picker = new ColorPicker { IsAlphaEnabled = false, IsColorChannelTextInputVisible = false, IsHexInputVisible = false, IsMoreButtonVisible = false, IsColorPreviewVisible = false, ColorSpectrumShape = ColorSpectrumShape.Box };
        var flyout = new Flyout { Content = picker };
        flyout.Opening += (_, _) => picker.Color = ((Microsoft.UI.Xaml.Media.SolidColorBrush)swatch.Background).Color;
        flyout.Opened += (_, _) => picker.ColorChanged += Picked;
        flyout.Closed += (_, _) => picker.ColorChanged -= Picked;
        void Picked(ColorPicker _, ColorChangedEventArgs e) => hex.Text = AppInk.Hex(e.NewColor);
        pick.Flyout = flyout;
        var colour = new Grid { ColumnSpacing = 8 };
        colour.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        colour.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        colour.Children.Add(pick);
        Grid.SetColumn(hex, 1);
        colour.Children.Add(hex);
        body.Children.Add(colour);

        // Null leaves the logo, "" removes it, else the picture to copy in.
        string? logo = null;
        Label("Logo");
        var logoRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var choose = Ui.Button("Choose a picture\u2026");
        var remove = Ui.Button("Remove");
        remove.Visibility = ownLogo ? Visibility.Visible : Visibility.Collapsed;
        var chosen = Ui.Text("", TextStyle.Small, 400, OnyxTheme.TextDimBrush);
        chosen.VerticalAlignment = VerticalAlignment.Center;
        chosen.MaxWidth = 180;
        chosen.TextTrimming = TextTrimming.CharacterEllipsis;
        logoRow.Children.Add(choose);
        logoRow.Children.Add(remove);
        logoRow.Children.Add(chosen);
        body.Children.Add(logoRow);

        ToggleSwitch? listed = null;
        AutoSuggestBox? into = null;
        if (app.Key != AppIdentity.Windows)
        {
            Label("Part of another app");
            into = new AutoSuggestBox { PlaceholderText = "Search apps to merge it into", FontFamily = OnyxFonts.Sans, FontSize = OnyxText.Size(TextStyle.Small) };
            AutomationProperties.SetName(into, "Merge into");
            // Ui.Field's look; the dialog's own resources would give it Windows'.
            into.CornerRadius = new CornerRadius(OnyxMetrics.RadiusSm);
            into.Resources["TextControlThemePadding"] = new Thickness(12, 9, 12, 9);
            into.Resources["TextControlBorderThemeThickness"] = into.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(1);
            foreach (var state in new[] { "", "PointerOver", "Focused" })
            {
                into.Resources[$"TextControlBackground{state}"] = OnyxTheme.SurfaceInsetBrush;
                into.Resources[$"TextControlForeground{state}"] = OnyxTheme.TextBrush;
                into.Resources[$"TextControlPlaceholderForeground{state}"] = OnyxTheme.TextFaintBrush;
                into.Resources[$"TextControlBorderBrush{state}"] = state == "Focused" ? OnyxTheme.AccentBrush : OnyxTheme.BorderInputBrush;
            }
            into.TextChanged += (_, e) =>
            {
                if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
                    into.ItemsSource = others.Select(o => o.Name).Where(n => n.Contains(into.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).Order(StringComparer.CurrentCultureIgnoreCase).Take(8).ToList();
            };
            body.Children.Add(into);
            listed = new ToggleSwitch { Header = null, OnContent = "Listed on Apps", OffContent = "Hidden from Apps", IsOn = !app.Hidden, Margin = new Thickness(0, 6, 0, 0) };
            AutomationProperties.SetName(listed, "Listed on Apps");
            foreach (var state in new[] { "", "PointerOver", "Pressed" })
            {
                listed.Resources[$"ToggleSwitchFillOn{state}"] = OnyxTheme.AccentFillBrush;
                listed.Resources[$"ToggleSwitchStrokeOn{state}"] = OnyxTheme.AccentFillBrush;
                listed.Resources[$"ToggleSwitchKnobFillOn{state}"] = OnyxTheme.OnAccentBrush;
            }
            body.Children.Add(listed);
        }
        var error = Ui.Text("", TextStyle.Small, 500, OnyxTheme.DangerBrush, wrap: true);
        error.Visibility = Visibility.Collapsed;
        body.Children.Add(error);

        var dialog = Shell.Dialog(ctx.Window, "Edit app", body);
        dialog.PrimaryButtonText = "Save";
        dialog.CloseButtonText = "Cancel";
        dialog.DefaultButton = ContentDialogButton.Primary;
        hex.TextChanged += (_, _) => Paint();
        choose.Click += async (_, _) =>
        {
            var files = new global::Windows.Storage.Pickers.FileOpenPicker();
            foreach (var type in AppIcons.Renderable) files.FileTypeFilter.Add(type);
            WinRT.Interop.InitializeWithWindow.Initialize(files, WinRT.Interop.WindowNative.GetWindowHandle(ctx.Window));
            if (await files.PickSingleFileAsync() is not { } file) return;
            logo = file.Path;
            chosen.Text = file.Name;
        };
        remove.Click += (_, _) =>
        {
            logo = "";
            chosen.Text = "Removed when saved";
        };

        string? next = null;
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            // Open until it is saved: a refusal is said here, with what was typed still in place.
            var wait = e.GetDeferral();
            string? refused;
            try
            {
                var typed = into?.Text.Trim() ?? "";
                var target = typed.Length == 0 ? null : others.FirstOrDefault(o => o.Name.Equals(typed, StringComparison.CurrentCultureIgnoreCase));
                var wanted = new AppSetting(name.Text, hex.Text.Trim() is { Length: > 0 } c ? c : null, listed is { IsOn: false }, target?.Key);
                refused = typed.Length > 0 && target is null ? $"No app is called \u201c{typed}\u201d."
                    : await Task.Run(() =>
                    {
                        if (AppSettings.Save(dataDir, AppPaths.AllowSystemDrive, app.Key, wanted) is { } why) return why;
                        if (logo is not null) SetLogo(LogoFolder(ctx), app.BaseName, logo);
                        return null;
                    });
                if (refused is null) next = target?.Key ?? app.Key;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or InvalidOperationException)
            {
                refused = $"Not saved. {ex.Message}";
            }
            if (refused is not null)
            {
                error.Text = refused;
                error.Visibility = Visibility.Visible;
                e.Cancel = true;
            }
            wait.Complete();
        };
        await dialog.ShowAsync();
        return next;
    }

    /// <summary>Copies a picture in under the app's own first name, in place of the one it had; "" only removes that.</summary>
    private static void SetLogo(string folder, string baseName, string picture)
    {
        Directory.CreateDirectory(folder);
        var to = Path.Combine(folder, AppIcons.FileStemFor(baseName) + Path.GetExtension(picture).ToLowerInvariant());
        var same = picture.Length > 0 && string.Equals(Path.GetFullPath(picture), to, StringComparison.OrdinalIgnoreCase);
        if (picture.Length > 0 && !same) File.Copy(picture, to, overwrite: true);
        foreach (var old in Directory.EnumerateFiles(folder).Where(f => AppIcons.IsNamedFor(f, baseName) && (picture.Length == 0 || !string.Equals(f, to, StringComparison.OrdinalIgnoreCase))).ToList())
            File.Delete(old);
    }
}
