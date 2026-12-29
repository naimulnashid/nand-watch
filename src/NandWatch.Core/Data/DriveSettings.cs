using NandWatch.Core.Drives;

namespace NandWatch.Core.Data;

/// <summary>What the owner calls a drive and the rating they give it, over the built-in ones.</summary>
public static class DriveSettings
{
    public const int LongestName = 40;

    /// <summary>
    /// What to keep: null for a name or a rating that is empty or what the app
    /// would use anyway, so a later correction to the built-in list still lands.
    /// </summary>
    public static (string? Label, decimal? RatedTbw) Own(string model, string? name, decimal? tbw)
    {
        var label = name?.Trim();
        if (label is { Length: > LongestName }) label = label[..LongestName].TrimEnd();
        return (string.IsNullOrEmpty(label) || label == Ratings.DisplayName(model) ? null : label,
            tbw is not > 0 || tbw == Ratings.For(model)?.Tbw ? null : tbw);
    }

    /// <summary>Saves both, waiting for a collection that is writing. Throws when the history cannot be written.</summary>
    public static void Save(string dataDir, bool allowSystemDrive, long driveId, string model, string? name, decimal? tbw)
    {
        using var mutex = new Mutex(false, LiveFolder.MutexName(dataDir));
        bool owned;
        try { owned = mutex.WaitOne(TimeSpan.FromSeconds(30)); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned) throw new IOException("The drives are being read. Try again in a moment.");
        try
        {
            using var conn = LiveFolder.Open(dataDir, allowSystemDrive);
            var (label, rated) = Own(model, name, tbw);
            HealthDb.SetDriveSettings(conn, driveId, rated, label);
        }
        finally { mutex.ReleaseMutex(); }
    }
}
