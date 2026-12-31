using NandWatch.Core.Query;

namespace NandWatch.Core.Tests;

public class HeavyUseTests
{
    private const long Gb = 1_000_000_000 / 512_000;
    private static readonly DateOnly First = new(2026, 11, 1);

    /// <summary>A reading every hour: each day's gigabytes land at noon, then today's at 10:00, 11:00 and so on.</summary>
    private static List<CounterPoint> Points(int days, int usual, params int[] today)
    {
        var points = new List<CounterPoint>();
        long value = 0, hours = 0;
        void Add(int day, int hour, int gb)
        {
            value += gb * Gb;
            points.Add(new CounterPoint(new DateTimeOffset(First.AddDays(day), new TimeOnly(hour, 7), TimeSpan.Zero), First.AddDays(day), value, hours++));
        }
        for (var d = 0; d < days; d++)
            for (var h = 0; h < 24; h++) Add(d, h, h == 12 ? usual : 0);
        for (var h = 0; h < 10; h++) Add(days, h, 0);
        for (var i = 0; i < today.Length; i++) Add(days, 10 + i, today[i]);
        return points;
    }

    private static Alert? Check(List<CounterPoint> points, bool reads = false) => HeavyUse.Check("Drive", points, reads, WriteHistory.ShortInterval);

    [Fact]
    public void A_day_far_past_the_usual_is_a_warning()
    {
        var alert = Check(Points(20, 60, 100, 60))!;
        Assert.Equal(("heavy-writes", AlertLevel.Warning), (alert.Kind, alert.Level));
        Assert.StartsWith("Drive: 160", alert.Title);
        Assert.EndsWith("written today", alert.Title);
    }

    [Fact]
    public void It_is_raised_once_a_day()
    {
        Assert.Null(Check(Points(20, 60, 100)));
        Assert.NotNull(Check(Points(20, 60, 100, 60)));
        Assert.Null(Check(Points(20, 60, 100, 60, 0)));
        Assert.Null(Check(Points(20, 60, 100, 60, 500)));
    }

    [Fact]
    public void Reads_need_a_bigger_jump()
    {
        Assert.Null(Check(Points(20, 60, 290), reads: true));
        Assert.Equal("heavy-reads", Check(Points(20, 60, 310), reads: true)!.Kind);
    }

    [Fact]
    public void A_quiet_drive_needs_100_GB()
    {
        Assert.Null(Check(Points(20, 2, 90)));
        Assert.NotNull(Check(Points(20, 2, 110)));
    }

    [Fact]
    public void Without_two_weeks_of_days_there_is_no_usual_day()
    {
        Assert.Null(Check(Points(13, 60, 900)));
        Assert.NotNull(Check(Points(14, 60, 900)));
    }

    [Fact]
    public void Several_days_read_at_once_are_not_a_heavy_day()
    {
        var points = Points(20, 60);
        var last = points[^1];
        points.Add(new CounterPoint(last.At.AddDays(5), last.LocalDate.AddDays(5), last.Value + 900 * Gb, last.PowerOnHours + 100));
        Assert.Null(Check(points));
    }

    [Fact]
    public void A_drive_read_once_a_day_says_which_day()
    {
        var points = Enumerable.Range(0, 20).Select(d => new CounterPoint(new DateTimeOffset(First.AddDays(d), new TimeOnly(12, 37), TimeSpan.Zero),
            First.AddDays(d), d * 30 * Gb + (d == 19 ? 200 * Gb : 0), d * 10)).ToList();
        Assert.EndsWith("written in the day to 20 Nov", HeavyUse.Check("Drive", points, false, WriteHistory.DailyInterval)!.Title);
    }
}
