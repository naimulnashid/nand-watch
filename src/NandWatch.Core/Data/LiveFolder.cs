using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Data.Sqlite;

namespace NandWatch.Core.Data;

/// <summary>
/// The folder the working database lives in: <c>live\</c> in the data folder,
/// or the one <see cref="HistorySettings.LiveDir"/> names. From Data Usage
/// Native's class of the same name.
/// </summary>
/// <remarks>
/// <para><b>Why it can be elsewhere:</b> the data folder is meant to be synced,
/// and a sync client reading a WAL database's three files while they are
/// written helps nobody: the backup is what is restored.</para>
/// <para><b>A missing database is never a new one while a backup exists.</b>
/// Starting empty would take one reading and then back that up over the whole
/// history, which nothing else keeps. <see cref="Open"/> restores instead, and
/// <see cref="HealthDb.Backup"/> refuses the overwrite as the second lock.</para>
/// </remarks>
public static class LiveFolder
{
    /// <summary>One writer at a time per data folder: a collection, or a move.</summary>
    public static string MutexName(string dataDir)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(dataDir).ToUpperInvariant()));
        return @"Local\NandWatch.Collector-" + Convert.ToHexString(hash, 0, 8);
    }

    /// <summary>One change to the history from the app, after any collection that is writing. Throws when it cannot be written.</summary>
    public static T Write<T>(string dataDir, bool allowSystemDrive, Func<SqliteConnection, T> change)
    {
        using var mutex = new Mutex(false, MutexName(dataDir));
        bool owned;
        try { owned = mutex.WaitOne(TimeSpan.FromSeconds(30)); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned) throw new IOException("The drives are being read. Try again in a moment.");
        try
        {
            using var conn = Open(dataDir, allowSystemDrive);
            return change(conn);
        }
        finally { mutex.ReleaseMutex(); }
    }

    /// <summary>The working database, opened for writing, restored from the backup if it is gone.</summary>
    public static SqliteConnection Open(string dataDir, bool allowSystemDrive = false, Action<string>? log = null)
    {
        var path = AppPaths.DatabasePath(dataDir);
        if (!allowSystemDrive) HealthDb.AssertNotOnSystemDrive(path);
        EnsureFolder(dataDir, Path.GetDirectoryName(path)!);
        var backup = AppPaths.BackupPath(dataDir);
        if (!File.Exists(path) && File.Exists(backup))
        {
            Restore(backup, path);
            log?.Invoke($"The database was missing; restored it from the backup of {File.GetLastWriteTime(backup):yyyy-MM-dd HH:mm}.");
        }
        return HealthDb.Open(path, allowSystemDrive);
    }

    /// <summary>Create the folder if needed. One outside the data folder is private to this user.</summary>
    private static void EnsureFolder(string dataDir, string dir)
    {
        if (Directory.Exists(dir)) return;
        var isDefault = string.Equals(Path.GetFullPath(dir), Path.GetFullPath(AppPaths.DefaultLiveDir(dataDir)), StringComparison.OrdinalIgnoreCase);
        if (isDefault || !OperatingSystem.IsWindows()) Directory.CreateDirectory(dir);
        else CreatePrivate(dir);
    }

    private static void Restore(string backup, string path)
    {
        using (var b = HealthDb.OpenRead(backup))
        {
            var check = HealthDb.Scalar<string>(b, "PRAGMA quick_check(1);");
            if (check != "ok") throw new IOException($"The database is missing and its backup {backup} is damaged ({check}). Nothing was started in its place; restore the backup from an older copy.");
        }
        // Left by the database that is gone, and not this one's to replay.
        foreach (var side in new[] { path + "-wal", path + "-shm" })
            if (File.Exists(side)) File.Move(side, $"{side}.orphan-{DateTime.Now:yyyyMMdd-HHmmss}");
        var tmp = $"{path}.{Environment.ProcessId}.restoring";
        File.Copy(backup, tmp, overwrite: true);
        try
        {
            // Another process may have restored it meanwhile: that one stands.
            if (!File.Exists(path)) File.Move(tmp, path);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    /// <summary>
    /// Move the working database to <paramref name="target"/>, or back into the
    /// data folder when null. The old file is left where it was, for the caller
    /// to report; the setting changes only once the copy is proven equal.
    /// </summary>
    public static (string From, string To) Move(string dataDir, string? target, bool allowSystemDrive = false)
    {
        var from = AppPaths.DatabasePath(dataDir);
        var dir = target is null ? AppPaths.DefaultLiveDir(dataDir) : Path.GetFullPath(target);
        var to = Path.Combine(dir, Path.GetFileName(from));
        if (string.Equals(Path.GetFullPath(from), to, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"The database is already in {dir}.");
        if (File.Exists(to)) throw new InvalidOperationException($"{to} already exists; nothing was moved. Move that file away first.");
        if (string.Equals(to, Path.GetFullPath(AppPaths.BackupPath(dataDir)), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("That is the backup's own folder.");
        if (!allowSystemDrive) HealthDb.AssertNotOnSystemDrive(to);

        using var mutex = new Mutex(false, MutexName(dataDir));
        bool owned;
        try { owned = mutex.WaitOne(TimeSpan.FromMinutes(1)); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned) throw new InvalidOperationException("A collection is still running; try again when it has finished.");
        try
        {
            EnsureFolder(dataDir, dir);
            using (var db = Open(dataDir, allowSystemDrive))
            {
                HealthDb.Checkpoint(db);
                HealthDb.CopyTo(db, to);
                if (Difference(db, to) is { } table)
                {
                    File.Delete(to);
                    throw new InvalidOperationException($"The copy differs from the original in {table}; nothing was moved.");
                }
            }
            var settings = HistorySettings.Load(dataDir);
            settings.LiveDir = target is null ? null : dir;
            settings.Save(dataDir);
            return (from, to);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    /// <summary>The first table whose rows are not the same in both, or null.</summary>
    [SuppressMessage("Security", "CA2100", Justification = "Table names come from the schema.")]
    private static string? Difference(SqliteConnection db, string other)
    {
        HealthDb.Exec(db, "ATTACH DATABASE $p AS other;", ("$p", other));
        try
        {
            var tables = new List<string>();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM main.sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
                using var r = cmd.ExecuteReader();
                while (r.Read()) tables.Add(r.GetString(0));
            }
            foreach (var t in tables)
            {
                using var cmd = db.CreateCommand();
                cmd.CommandText = $"""
                    SELECT (SELECT COUNT(*) FROM main."{t}") <> (SELECT COUNT(*) FROM other."{t}")
                        OR EXISTS (SELECT * FROM main."{t}" EXCEPT SELECT * FROM other."{t}")
                    """;
                if ((long)cmd.ExecuteScalar()! != 0) return t;
            }
            return null;
        }
        finally
        {
            HealthDb.Exec(db, "DETACH DATABASE other;");
        }
    }

    /// <summary>
    /// A folder for this user, SYSTEM and Administrators, inheriting nothing:
    /// at a drive's root it would inherit "Authenticated Users: Modify".
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static void CreatePrivate(string dir)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[]
                 {
                     WindowsIdentity.GetCurrent().User!,
                     new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                     new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                 })
        {
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }
        new DirectoryInfo(dir).Create(security);
    }
}
