using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NandWatch.App.Theme;
using NandWatch.Core;
using NandWatch.Core.Data;
using NandWatch.Core.Drives;
using NandWatch.Core.Query;

namespace NandWatch.App.Views;

/// <summary>
/// A drive's name and endurance rating, set over the built-in ones. An empty
/// field goes back to what the app uses by itself, which its placeholder shows.
/// </summary>
public static class DriveDialog
{
    /// <summary>True when something was saved.</summary>
    public static async Task<bool> Show(PageContext ctx, DriveRow drive)
    {
        if (ctx.State.DataDir is not { } dataDir || ctx.Window.Content?.XamlRoot is null) return false;
        var builtIn = Ratings.For(drive.Model);
        // A rating set for the drive, not the built-in one, is what the field holds.
        var (_, rated) = DriveSettings.Own(drive.Model, null, drive.RatedTbw);
        var ratedText = rated?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";

        var name = Ui.Field("Name", drive.Label ?? "", Ratings.DisplayName(drive.Model));
        name.MaxLength = DriveSettings.LongestName;
        var rating = Ui.Field("Endurance rating in TBW", ratedText, builtIn?.Tbw.ToString("0.###", CultureInfo.InvariantCulture) ?? "From the maker's page");
        rating.MaxLength = 9;
        rating.BeforeTextChanging += (_, e) => e.Cancel = e.NewText.Any(c => c is not ('.' or (>= '0' and <= '9'))) || e.NewText.Count(c => c == '.') > 1;

        var body = new StackPanel { Width = 420, Spacing = 8 };
        body.Children.Add(Ui.Text("Name", TextStyle.Small, 500, OnyxTheme.TextDimBrush));
        body.Children.Add(name);
        var label = Ui.Text("Endurance rating (TBW)", TextStyle.Small, 500, OnyxTheme.TextDimBrush);
        label.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(label);
        body.Children.Add(rating);
        var error = Ui.Text("", TextStyle.Small, 500, OnyxTheme.DangerBrush, wrap: true);
        error.Visibility = Visibility.Collapsed;
        body.Children.Add(error);

        var dialog = Shell.Dialog(ctx.Window, "Edit drive", body);
        dialog.PrimaryButtonText = "Save";
        dialog.CloseButtonText = "Cancel";
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.IsPrimaryButtonEnabled = false;

        decimal? Tbw() => decimal.TryParse(rating.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) ? v : null;
        void Check() => dialog.IsPrimaryButtonEnabled = (name.Text != (drive.Label ?? "") || rating.Text != ratedText) && (rating.Text.Length == 0 || Tbw() > 0);
        name.TextChanged += (_, _) => Check();
        rating.TextChanged += (_, _) => Check();

        var saved = false;
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            // Open until it is saved: a failure is said here, with what was typed still in place.
            var wait = e.GetDeferral();
            var (text, tbw) = (name.Text, Tbw());
            try
            {
                await Task.Run(() => DriveSettings.Save(dataDir, AppPaths.AllowSystemDrive, drive.Id, drive.Model, text, tbw));
                saved = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or InvalidOperationException)
            {
                error.Text = $"Not saved. {ex.Message}";
                error.Visibility = Visibility.Visible;
                e.Cancel = true;
            }
            finally { wait.Complete(); }
        };
        await dialog.ShowAsync();
        return saved;
    }
}
