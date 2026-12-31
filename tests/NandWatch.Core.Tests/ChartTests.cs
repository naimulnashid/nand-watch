using NandWatch.Core.Data;
using NandWatch.Core.Query;
using NandWatch.Core.View;

namespace NandWatch.Core.Tests;

public class SeriesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 24, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_gap_longer_than_allowed_breaks_the_line()
    {
        TimePoint P(double hours) => new(T0.AddHours(hours), hours);
        var runs = Series.Runs([P(0), P(1), P(2), P(6), P(7)], TimeSpan.FromHours(2));
        Assert.Equal([3, 2], runs.Select(r => r.Count));
    }

    [Fact]
    public void Last_per_day_keeps_each_days_final_item_in_order()
    {
        var items = new[] { (D: 1, V: 10), (D: 1, V: 11), (D: 2, V: 20), (D: 4, V: 40), (D: 4, V: 41) };
        var last = Series.LastPerDay(items, x => new DateOnly(2026, 10, x.D));
        Assert.Equal([11, 20, 41], last.Select(x => x.V));
    }

    [Fact]
    public void Temperatures_and_free_space_come_back_from_the_history()
    {
        using var db = new TestDb();
        var drive = new DriveIdentity("Example", "0000_0000_0000_0009.", "FW1");
        var id = HealthDb.UpsertDrive(db.Conn, drive, T0);
        for (var h = 0; h < 30; h++)
        {
            var at = T0.AddHours(h);
            var run = HealthDb.StartRun(db.Conn, "scheduled", at);
            HealthDb.InsertReading(db.Conn, run, id, new DriveReading { Drive = drive, DiskNumber = 0, At = at, SensorTemperatureC = (short)(30 + h % 5) }, TimeZoneInfo.Utc);
            HealthDb.InsertVolume(db.Conn, run, id, new VolumeReading("C:", 0, 1_000, 500 - h), at, TimeZoneInfo.Utc);
            HealthDb.FinishRun(db.Conn, run, "ok", 1, null, 10, null, at);
        }

        var temps = HealthQueries.Temperatures(db.Conn, id, T0.AddHours(20));
        Assert.Equal(10, temps.Count);
        Assert.Equal(30 + 20 % 5, temps[0].Value);

        var free = Assert.Single(HealthQueries.FreeSpace(db.Conn, id, T0));
        Assert.Equal("C:", free.Letter);
        Assert.Equal(1_000, free.TotalBytes);
        // Two local days, each its last reading: hour 23, then hour 29.
        Assert.Equal([500d - 23, 500d - 29], free.Free.Select(p => p.Value));
        Assert.Equal(30, HealthQueries.Summary(db.Conn).Runs);
    }
}

public class DailyBytesTests
{
    private static readonly DateOnly Sat = new(2026, 10, 24);   // a Saturday: row 0 of Onyx's Saturday-first weeks

    private static readonly List<DayWrites> Days =
    [
        new(Sat.AddDays(1), 2, DayState.Known, false),
        new(Sat.AddDays(2), 0, DayState.Off, false),
        new(Sat.AddDays(3), null, DayState.Unknown, false),
        new(Sat.AddDays(4), 0, DayState.Known, false),
        new(Sat.AddDays(5), 5, DayState.Known, true),
    ];

    [Fact]
    public void An_off_day_is_a_recorded_zero_and_an_unknown_day_no_record()
    {
        Assert.Equal([2 * 512_000d, 0, null, 0, 5 * 512_000d], DailyBytes.Points(Days).Select(p => p.Value));
        Assert.Equal(["2026-10-25", "2026-10-26", "2026-10-28", "2026-10-29"], DailyBytes.Recorded(Days).Select(d => d.Date));
    }

    [Fact]
    public void Several_days_writes_on_one_day_set_no_scale()
    {
        DayWrites pause = new(Sat.AddDays(6), 900, DayState.Known, true, DaysCovered: 4);
        Assert.Equal([1, 1, 1, 1, 1, 4], DailyBytes.Points([.. Days, pause]).Select(p => p.Days));
        Assert.Equal(5 * 512_000d, Charts.DailyMax(DailyBytes.Points([.. Days, pause])));
        Assert.Equal(5 * 512_000L, DailyBytes.Peak([.. Days, pause]));
        Assert.Equal(DailyBytes.Recorded(Days), DailyBytes.Recorded([.. Days, pause]));   // no coloured cell
        Assert.Equal("461 MB over 4 days", DailyBytes.OverDays(pause));
    }

    [Fact]
    public void The_trays_line_is_the_newest_day_and_says_which_day_it_is()
    {
        var today = Sat.AddDays(5);
        Assert.Equal("3 MB written today, 0 B yesterday", DailyBytes.Newest(Days, today, false));
        Assert.Equal("3 MB written on 29 Oct", DailyBytes.Newest(Days, today.AddDays(1), false));
        Assert.Equal("3 MB written in the day to 29 Oct", DailyBytes.Newest(Days, today, true));
        Assert.Equal("1 MB written today", DailyBytes.Newest([new(today.AddDays(-1), null, DayState.Unknown, false), new(today, 2, DayState.Known, true)], today, false));
        Assert.Equal("461 MB written over 4 days", DailyBytes.Newest([.. Days, new(today.AddDays(1), 900, DayState.Known, true, DaysCovered: 4)], today.AddDays(1), true));
        Assert.Null(DailyBytes.Newest([], today, false));
    }

    [Theory]
    [InlineData(0, 1)]        // the first day
    [InlineData(68, 1)]       // ten weeks: still one full card
    [InlineData(181, 1)]      // the last Friday that fits
    [InlineData(182, 2)]
    [InlineData(400, 3)]
    public void The_heat_maps_are_full_width_and_end_today(int age, int count)
    {
        var today = Sat.AddDays(181);   // a Friday, the end of a week
        var first = today.AddDays(-age);
        List<(string Date, long Total)> daily = [.. Enumerable.Range(0, age + 1).Select(i => (Heatmap.Iso(first.AddDays(i)), 1L))];
        var blocks = DailyBytes.Blocks(daily, today);
        Assert.Equal(count, blocks.Count);
        Assert.All(blocks, b => Assert.Equal(Heatmap.Weeks * 7, b.Cells.Count(c => !c.Hidden)));
        Assert.Equal(Heatmap.Iso(today), blocks[^1].Last);
        Assert.Equal(age + 1, blocks.Sum(b => b.Total));   // every day once
        Assert.Equal(Heatmap.Weeks, DailyBytes.Blocks([], today)[0].Cells.Max(c => c.Column) + 1);
    }

    [Fact]
    public void Each_kind_of_day_keeps_its_own_cell_in_Onyx_heat_map()
    {
        var block = Assert.Single(Heatmap.Expanded(DailyBytes.Recorded(Days), Sat.AddDays(5)));
        var week = block.Cells.Where(c => c.Column == 0).ToList();
        // Before the first reading: hidden. Unknown: drawn as "no data". Off and known: recorded.
        Assert.Equal([true, false, false, false, false, false, true], week.Select(c => c.Hidden));
        Assert.Equal([false, true, true, false, true, true, false], week.Select(c => c.Known));
        Assert.Equal(7 * 512_000L, block.Total);
        Assert.Equal(5 * 512_000L, block.Peak);
        Assert.Equal(2, block.ActiveDays);   // a quiet day, off or known, is not active
        Assert.Equal("2026-10-25", block.First);
    }
}

public class TimeTickTests
{
    private static readonly TimeZoneInfo Dhaka = TimeZoneInfo.CreateCustomTimeZone("UTC+6", TimeSpan.FromHours(6), "UTC+6", "UTC+6");

    [Fact]
    public void Two_days_get_hour_ticks_on_round_local_hours()
    {
        var start = new DateTimeOffset(2026, 10, 24, 14, 20, 0, TimeSpan.FromHours(6));
        var ticks = TimeTicks.For(start, start.AddDays(2), Dhaka, 8);
        Assert.InRange(ticks.Count, 2, 8);
        Assert.All(ticks, t => Assert.Equal(0, TimeZoneInfo.ConvertTime(t.At, Dhaka).Minute));
        Assert.Contains(ticks, t => t.Label == "25 Oct");   // midnight names its day
    }

    [Fact]
    public void Years_ahead_get_year_ticks()
    {
        var start = new DateTimeOffset(2026, 10, 24, 0, 0, 0, TimeSpan.FromHours(6));
        var ticks = TimeTicks.For(start, start.AddYears(6), Dhaka, 7);
        Assert.Equal(["2027", "2028", "2029", "2030", "2031", "2032"], ticks.Select(t => t.Label));
    }

    [Fact]
    public void Months_name_the_year_on_january_and_the_first_tick()
    {
        var start = new DateTimeOffset(2026, 9, 15, 0, 0, 0, TimeSpan.FromHours(6));
        var ticks = TimeTicks.For(start, start.AddMonths(5), Dhaka, 6);
        Assert.Equal(["Oct 2026", "Nov", "Dec", "Jan 2027", "Feb"], ticks.Select(t => t.Label));
    }
}
