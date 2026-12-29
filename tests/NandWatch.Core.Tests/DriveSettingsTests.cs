using NandWatch.Core.Data;
using NandWatch.Core.Query;

namespace NandWatch.Core.Tests;

public class DriveSettingsTests
{
    private const string Known = "Micron_2400_MTFDKBA512QFM";

    [Fact]
    public void Only_what_differs_from_the_built_in_name_and_rating_is_kept()
    {
        Assert.Equal((null, null), DriveSettings.Own(Known, "", null));
        Assert.Equal((null, null), DriveSettings.Own(Known, " Micron 2400 512 GB ", 150));
        Assert.Equal(("Laptop", 200m), DriveSettings.Own(Known, " Laptop ", 200));
        Assert.Equal((null, null), DriveSettings.Own("Unknown", "Unknown", 0));
        Assert.Equal(DriveSettings.LongestName, DriveSettings.Own(Known, new string('x', 200), null).Label!.Length);
    }

    [Fact]
    public void A_saved_name_and_rating_are_read_back_and_clearing_them_brings_the_built_in_ones_back()
    {
        var dir = Directory.CreateTempSubdirectory("nandwatch-settings-").FullName;
        try
        {
            using (var conn = LiveFolder.Open(dir, allowSystemDrive: true))
                HealthDb.Exec(conn, "INSERT INTO drives (model, device_id, firmware, first_seen_utc, last_seen_utc) VALUES ($m, 'x', '1', '2026-01-01T00:00:00.000Z', '2026-01-01T00:00:00.000Z');", ("$m", Known));

            DriveSettings.Save(dir, true, 1, Known, "Laptop", 200.5m);
            var set = Read(dir);
            Assert.Equal(("Laptop", 200.5m), (set.Title, set.RatedTbw!.Value));

            DriveSettings.Save(dir, true, 1, Known, "", null);
            var cleared = Read(dir);
            Assert.Equal(("Micron 2400 512 GB", 150m), (cleared.Title, cleared.RatedTbw!.Value));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(dir, recursive: true);
        }
    }

    private static DriveRow Read(string dir)
    {
        using var conn = HealthDb.OpenRead(AppPaths.DatabasePath(dir));
        return HealthQueries.Drives(conn).Single();
    }
}
