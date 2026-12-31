using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using NandWatch.Core.Data;
using NandWatch.Core.Naming;
using NandWatch.Core.Query;

namespace NandWatch.Core.Apps;

/// <summary>What the owner set for an app. Null, or false, is "as the app has it".</summary>
public sealed record AppSetting(string? Name = null, string? Color = null, bool Hidden = false, string? MergedInto = null);

/// <summary>
/// An app's name, colour, whether it is listed, and which other app it is
/// part of, set over what NAND Watch works out. Nothing recorded changes, so
/// all of it can be undone.
/// </summary>
/// <remarks>
/// A shown name keys an app's colour and logo, so no two apps may share one;
/// a renamed app keeps its first name's logo and brand colour.
/// </remarks>
public static partial class AppSettings
{
    public const int LongestName = 60;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>Empty before a version-5 app opened the history.</summary>
    public static IReadOnlyDictionary<string, AppSetting> Read(SqliteConnection conn)
    {
        var map = new Dictionary<string, AppSetting>();
        if (!HealthQueries.HasTable(conn, "app_settings")) return map;
        using var cmd = HealthDb.Command(conn, "SELECT key, name, color, hidden, merged_into FROM app_settings;");
        using var r = cmd.ExecuteReader();
        while (r.Read())
            map[r.GetString(0)] = new(r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetInt64(3) != 0, r.IsDBNull(4) ? null : r.GetString(4));
        return map;
    }

    /// <summary>Stores it, or says why not. What equals the app's own is kept as nothing, so a better rule still lands.</summary>
    /// <returns>Null when it was stored.</returns>
    public static string? Save(SqliteConnection conn, string key, AppSetting wanted)
    {
        var apps = AppHistory.Read(conn).Apps;
        var settings = Read(conn);
        if (!apps.TryGetValue(key, out var app)) return "That app is not in the history.";

        var name = Spaces().Replace(new string((wanted.Name ?? "").Where(c => !char.IsControl(c)).ToArray()), " ").Trim();
        if (name.Length > LongestName) return $"Use at most {LongestName} characters.";
        if (name == app.BaseName) name = "";
        bool Merged(string k) => settings.GetValueOrDefault(k)?.MergedInto is not null;
        if (wanted.MergedInto is null)
        {
            var shown = name.Length > 0 ? name : app.BaseName;
            if (name.Length > 0 && (name.Equals("Others", StringComparison.OrdinalIgnoreCase) || name.Equals("Other", StringComparison.OrdinalIgnoreCase)))
                return "That name is what the charts call the rest.";
            // A clash with an app that was never renamed is let through when this one goes back to its own name: refusing would trap it.
            if (apps.Values.Any(a => a.Key != key && !Merged(a.Key) && a.Name.Equals(shown, StringComparison.OrdinalIgnoreCase) && (name.Length > 0 || a.Name != a.BaseName)))
                return "Another app already has that name.";
        }
        if (wanted.Color is { } c && !AppColors.TryParse(c, out _)) return "Use a colour like #2f6790.";

        if (wanted.MergedInto is { } into)
        {
            if (key == AppIdentity.Windows) return "\"Windows\" is what no app could be named for: it cannot be part of one.";
            if (into == key || !apps.ContainsKey(into) || Merged(into)) return "Choose another app to merge it into.";
            // What was part of this one goes with it: a merge is never two deep.
            HealthDb.Exec(conn, "UPDATE app_settings SET merged_into = $i WHERE merged_into = $k;", ("$i", into), ("$k", key));
        }

        var own = new AppSetting(name.Length > 0 ? name : null, wanted.Color?.ToLowerInvariant(), wanted.Hidden, wanted.MergedInto);
        if (own == new AppSetting()) HealthDb.Exec(conn, "DELETE FROM app_settings WHERE key = $k;", ("$k", key));
        else
            HealthDb.Exec(conn, """
                INSERT INTO app_settings (key, name, color, hidden, merged_into) VALUES ($k, $n, $c, $h, $m)
                ON CONFLICT (key) DO UPDATE SET name = excluded.name, color = excluded.color, hidden = excluded.hidden, merged_into = excluded.merged_into;
                """, ("$k", key), ("$n", own.Name), ("$c", own.Color), ("$h", own.Hidden ? 1 : 0), ("$m", own.MergedInto));
        return null;
    }

    /// <summary>As above, from the app: waits for a collection that is writing, and is stored whole or not at all.</summary>
    public static string? Save(string dataDir, bool allowSystemDrive, string key, AppSetting wanted) =>
        LiveFolder.Write(dataDir, allowSystemDrive, conn =>
        {
            using var tx = conn.BeginTransaction();
            var refused = Save(conn, key, wanted);
            if (refused is null) tx.Commit();
            return refused;
        });
}
