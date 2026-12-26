using System.Text.Json;

namespace NandWatch.Core;

/// <summary>
/// Settings that belong to the history rather than the install, so they live
/// in the data folder and survive a reset: <c>settings.json</c>, as in Data
/// Usage Native and Screen Time Native.
/// </summary>
public sealed class HistorySettings
{
    /// <summary>
    /// The folder of the working database when it is not <c>live\</c> in the
    /// data folder, so a sync client need not see it. Set by
    /// <see cref="Data.LiveFolder.Move"/>.
    /// </summary>
    public string? LiveDir { get; set; }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string PathIn(string dataDir) => Path.Combine(dataDir, "settings.json");

    /// <summary>
    /// Read strictly: an unreadable file throws rather than passing for "not
    /// set", which would start a second history in the default folder.
    /// Retried, since a sync client can hold the file for a moment.
    /// </summary>
    public static HistorySettings Load(string dataDir)
    {
        var path = PathIn(dataDir);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.Exists(path) ? JsonSerializer.Deserialize<HistorySettings>(File.ReadAllText(path), Options) ?? new() : new();
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                if (attempt == 5) throw new IOException($"{path} could not be read, so the database's folder is unknown: {ex.Message}", ex);
                Thread.Sleep(100);
            }
        }
    }

    public void Save(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        var path = PathIn(dataDir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
        File.Move(tmp, path, overwrite: true);
    }
}
