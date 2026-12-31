using System.Globalization;
using System.Text.Json;

namespace NandWatch.AppTracer;

/// <summary>One program's bytes on one disk in a day.</summary>
public sealed record Row(string Program, long Written, long Read);

/// <param name="Descriptor">Windows' device descriptor for the disk, raw: the collector decides which drive it is.</param>
public sealed record DiskDay(string Descriptor, IReadOnlyList<Row> Rows);

/// <summary>
/// A day's totals as the tracer writes them, one file a day named for the
/// local date. Each save is the whole day so far, so a missed collection
/// loses nothing, and a restart carries on from the file.
/// </summary>
public sealed record DayFile(DateOnly Date, DateTimeOffset Since, DateTimeOffset Saved, long Lost, IReadOnlyList<DiskDay> Disks)
{
    /// <summary>How long a day waits to be collected.</summary>
    public const int KeepDays = 35;

    public static string PathFor(string folder, DateOnly date) => Path.Combine(folder, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");

    public void Write(string folder)
    {
        var path = PathFor(folder, Date);
        var tmp = path + ".tmp";
        using (var file = File.Create(tmp))
        using (var w = new Utf8JsonWriter(file))
        {
            w.WriteStartObject();
            w.WriteNumber("version", 1);
            w.WriteString("date", Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            w.WriteString("sinceUtc", Since.ToUniversalTime());
            w.WriteString("savedUtc", Saved.ToUniversalTime());
            w.WriteNumber("eventsLost", Lost);
            w.WriteStartArray("disks");
            foreach (var disk in Disks)
            {
                w.WriteStartObject();
                w.WriteString("descriptor", disk.Descriptor);
                w.WriteStartArray("programs");
                foreach (var row in disk.Rows)
                {
                    w.WriteStartObject();
                    w.WriteString("id", row.Program);
                    w.WriteNumber("w", row.Written);
                    w.WriteNumber("r", row.Read);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>The day's file, or null when there is none or it cannot be read.</summary>
    public static DayFile? Read(string path)
    {
        try { return File.Exists(path) ? Parse(File.ReadAllText(path)) : null; }
        catch (IOException) { return null; }
    }

    public static DayFile? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var o = doc.RootElement;
            if (o.GetProperty("version").GetInt32() != 1) return null;
            var disks = o.GetProperty("disks").EnumerateArray().Select(d => new DiskDay(d.GetProperty("descriptor").GetString()!,
                [.. d.GetProperty("programs").EnumerateArray().Select(p => new Row(p.GetProperty("id").GetString()!, p.GetProperty("w").GetInt64(), p.GetProperty("r").GetInt64()))])).ToList();
            return new DayFile(DateOnly.ParseExact(o.GetProperty("date").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                o.GetProperty("sinceUtc").GetDateTimeOffset(), o.GetProperty("savedUtc").GetDateTimeOffset(), o.GetProperty("eventsLost").GetInt64(), disks);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>This day with another part of the same day added to it.</summary>
    public DayFile Plus(DayFile? earlier)
    {
        if (earlier is null || earlier.Date != Date) return this;
        var disks = earlier.Disks.Concat(Disks).GroupBy(d => d.Descriptor).Select(g => new DiskDay(g.Key,
            [.. g.SelectMany(d => d.Rows).GroupBy(r => r.Program, StringComparer.OrdinalIgnoreCase)
                .Select(r => new Row(r.First().Program, r.Sum(x => x.Written), r.Sum(x => x.Read)))
                .OrderByDescending(r => r.Written + r.Read)])).ToList();
        return this with { Since = earlier.Since < Since ? earlier.Since : Since, Lost = Lost + earlier.Lost, Disks = disks };
    }

    /// <summary>Removes days past <see cref="KeepDays"/>, by their own names only.</summary>
    public static void Prune(string folder, DateOnly today)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "????-??-??.json"))
            if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                && date < today.AddDays(-KeepDays))
                File.Delete(file);
    }
}
