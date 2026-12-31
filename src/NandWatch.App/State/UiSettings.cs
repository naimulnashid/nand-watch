using System.Text.Json;
using System.Text.Json.Serialization;
using NandWatch.Core;
using NandWatch.Core.View;

namespace NandWatch.App.State;

/// <summary>
/// The app's own preferences, in the local folder: cheap to lose, so they do
/// not belong with the history on the data drive. A file that cannot be read
/// means the defaults for now, and is never saved over with them.
/// </summary>
public sealed class UiSettings
{
    /// <summary>"dark", "light" or "system". Dark by default; system follows Windows' app mode.</summary>
    public string Theme { get; set; } = "dark";

    /// <summary>Page zoom, 0.5 to 2: Ctrl+Plus / Ctrl+Minus / Ctrl+0, as in a browser.</summary>
    public double Zoom { get; set; } = 1;

    /// <summary>
    /// Alerts as Windows notifications. On by default. The collector reads
    /// this same key (<see cref="Core.Preferences.Notify"/>), so the name is a
    /// contract between the two.
    /// </summary>
    public bool Notify { get; set; } = true;

    /// <summary>Closing the window leaves the app in the tray. Off by default (the owner's decision): nothing needs to stay resident.</summary>
    public bool CloseToTray { get; set; }

    /// <summary>The drive last chosen in the sidebar; null is all of them.</summary>
    public long? Drive { get; set; }

    /// <summary>The sidebar is folded to its icons.</summary>
    public bool SidebarCollapsed { get; set; }

    /// <summary>How the Apps page lists them: "table" or "grid".</summary>
    public string AppsView { get; set; } = "table";

    /// <summary>The last good run a stall was already announced for, so a stall is announced once.</summary>
    public DateTimeOffset? NotifiedStallSince { get; set; }

    private static string FilePath => Path.Combine(AppPaths.LocalDir, "app-settings.json");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>These are defaults standing in for a file that could not be read: saving them would lose what it holds.</summary>
    [JsonIgnore]
    public bool StandIn { get; private init; }

    public static UiSettings Load()
    {
        try
        {
            return SettingsFile.Read(FilePath) is { } text ? JsonSerializer.Deserialize<UiSettings>(text) ?? new UiSettings() : new UiSettings();
        }
        catch (IOException)
        {
            return new UiSettings { StandIn = true };
        }
        catch (JsonException)
        {
            // Damaged: nothing in it to keep.
            return new UiSettings();
        }
    }

    /// <summary>The notification toggle's words, in the tray menu and in the window's Settings.</summary>
    public const string NotifyLabel = "Notify when a drive needs attention";

    /// <summary>
    /// Changes one thing in the file as it is now, not as this process loaded
    /// it: the window and the tray both write it, and each would otherwise
    /// write back the other's toggle as it was.
    /// </summary>
    public static UiSettings Change(Action<UiSettings> edit)
    {
        var current = Load();
        edit(current);
        current.Save();
        return current;
    }

    private void Save()
    {
        if (StandIn) return;
        try
        {
            SettingsFile.Write(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch (IOException)
        {
            // A preference that did not stick is not worth an error.
        }
    }
}
