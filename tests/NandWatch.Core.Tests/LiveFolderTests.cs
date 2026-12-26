using Microsoft.Data.Sqlite;
using NandWatch.Core.Data;

namespace NandWatch.Core.Tests;

/// <summary>Where the working database is, and that losing it never costs the history.</summary>
public sealed class LiveFolderTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 6, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nandwatch-test-" + Guid.NewGuid().ToString("N"));
    private string Data => Path.Combine(_root, "data");
    private string Away => Path.Combine(_root, "away", "nand-watch");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static long Runs(SqliteConnection db) => HealthDb.Scalar<long>(db, "SELECT COUNT(*) FROM runs;");

    private static void AddRuns(SqliteConnection db, int count)
    {
        for (var i = 0; i < count; i++) HealthDb.StartRun(db, "scheduled", T0.AddHours(i));
    }

    private void Seed()
    {
        using var db = LiveFolder.Open(Data, allowSystemDrive: true);
        AddRuns(db, 20);
        Assert.Equal("ok", HealthDb.Backup(db, AppPaths.BackupPath(Data), T0));
    }

    [Fact]
    public void A_missing_database_is_restored_not_started_empty()
    {
        Seed();
        Directory.Delete(AppPaths.DefaultLiveDir(Data), recursive: true);
        var said = "";
        using var db = LiveFolder.Open(Data, true, s => said = s);
        Assert.Equal(20, Runs(db));
        Assert.Contains("restored", said);
    }

    [Fact]
    public void An_old_wal_is_not_replayed_into_the_restored_database()
    {
        Seed();
        var path = AppPaths.DatabasePath(Data);
        File.Delete(path);
        File.WriteAllBytes(path + "-wal", new byte[4096]);
        using var db = LiveFolder.Open(Data, true);
        Assert.Equal(20, Runs(db));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.orphan-*"));
    }

    [Fact]
    public void A_damaged_backup_is_not_replaced_by_an_empty_database()
    {
        Seed();
        var path = AppPaths.DatabasePath(Data);
        File.Delete(path);
        File.WriteAllText(AppPaths.BackupPath(Data), new string('x', 9000));
        Assert.ThrowsAny<Exception>(() => LiveFolder.Open(Data, true));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void A_much_shorter_history_never_replaces_the_backup()
    {
        Seed();
        using (var fresh = HealthDb.Open(Path.Combine(_root, "fresh.db"), true))
        {
            AddRuns(fresh, 1);
            Assert.StartsWith("failed: kept the existing backup", HealthDb.Backup(fresh, AppPaths.BackupPath(Data), T0));
            Assert.Null(HealthDb.GetMeta(fresh, "last_backup_utc"));
        }
        using var kept = HealthDb.OpenRead(AppPaths.BackupPath(Data));
        Assert.Equal(20, Runs(kept));
    }

    [Fact]
    public void A_move_is_followed_and_survives_a_reset()
    {
        Seed();
        var (from, to) = LiveFolder.Move(Data, Away, true);
        Assert.Equal(to, AppPaths.DatabasePath(Data));
        Assert.True(File.Exists(from));
        using (var db = LiveFolder.Open(Data, true))
        {
            Assert.Equal(20, Runs(db));
            Assert.Equal(HealthDb.Iso(T0), HealthDb.GetMeta(db, "last_backup_utc"));   // a move is not a backup
        }

        // The live folder's drive wiped too: the setting and the backup are enough.
        Directory.Delete(Path.Combine(_root, "away"), recursive: true);
        using (var db = LiveFolder.Open(Data, true)) Assert.Equal(20, Runs(db));
        Assert.True(File.Exists(to));
        if (OperatingSystem.IsWindows()) Assert.True(new DirectoryInfo(Away).GetAccessControl().AreAccessRulesProtected);
    }

    [Fact]
    public void A_move_refuses_to_overwrite_and_can_be_undone()
    {
        Seed();
        var (from, _) = LiveFolder.Move(Data, Away, true);
        Assert.Throws<InvalidOperationException>(() => LiveFolder.Move(Data, Away, true));
        Assert.Throws<InvalidOperationException>(() => LiveFolder.Move(Data, null, true));   // the old copy is there
        File.Delete(from);
        Assert.Equal(from, LiveFolder.Move(Data, null, true).To);
        Assert.Null(HistorySettings.Load(Data).LiveDir);
    }

    [Fact]
    public void An_unreadable_settings_file_is_not_read_as_no_setting()
    {
        Seed();
        File.WriteAllText(HistorySettings.PathIn(Data), "{ half a fi");
        Assert.Throws<IOException>(() => AppPaths.DatabasePath(Data));
        Assert.Throws<IOException>(() => LiveFolder.Open(Data, true));
    }
}
