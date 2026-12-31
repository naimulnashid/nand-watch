using System.Buffers.Binary;
using System.Text;
using NandWatch.AppTracer;
using NandWatch.Core.Apps;
using NandWatch.Core.Data;
using NandWatch.Core.Query;

namespace NandWatch.Core.Tests;

public class AppTracerTests
{
    private static byte[] Bytes(int length, params (int At, ulong Value, int Size)[] fields)
    {
        var b = new byte[length];
        foreach (var (at, value, size) in fields)
            if (size == 8) BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(at), value);
            else BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), (uint)value);
        return b;
    }

    [Fact]
    public void A_disk_event_is_read_from_its_offsets()
    {
        var d = Bytes(52, (0, 1, 4), (8, 65_536, 4), (24, 0xAABB, 8), (48, 77, 4));
        Assert.Equal(new DiskTransfer(1, 65_536, 0xAABB, 77), KernelEvents.Disk(d, 3));
        Assert.Null(KernelEvents.Disk(d, 2));
        Assert.Null(KernelEvents.Disk(d.AsSpan(0, 51), 3));
    }

    [Fact]
    public void A_file_event_is_read_from_its_offsets() =>
        Assert.Equal(new NandWatch.AppTracer.FileAccess(0xAABB, 77), KernelEvents.File(Bytes(48, (24, 0xAABB, 8), (32, 77, 4), (36, 4096, 4)), 3));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_process_event_gives_its_name_and_command_line(bool sid)
    {
        var head = Bytes(36, (8, 1234, 4));
        var user = sid ? Bytes(16 + 8 + 4 * 5, (0, 0xFFFF8000, 8)) : new byte[4];
        if (sid) user[17] = 5;
        byte[] d = [.. head, .. user, .. "svchost.exe\0"u8, .. Encoding.Unicode.GetBytes("svchost.exe -k netsvcs -p -s BITS\0"), 0, 0];
        Assert.Equal(new ProcessStart(1234, "svchost.exe", "svchost.exe -k netsvcs -p -s BITS"), KernelEvents.ProcessStarted(d, 4));
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\svchost.exe", "svchost.exe", @"svchost.exe -k netsvcs -p -s BITS", "svc:BITS")]
    [InlineData(@"C:\Windows\System32\svchost.exe", "svchost.exe", @"svchost.exe -k DcomLaunch -p", @"exe:C:\Windows\System32\svchost.exe")]
    [InlineData(@"C:\Apps\tool.exe", "tool.exe", @"tool.exe -s secret", @"exe:C:\Apps\tool.exe")]
    [InlineData(null, "gone.exe", "", "exe:gone.exe")]
    [InlineData("Registry", "Registry", "", Tally.Windows)]
    [InlineData(null, "MemCompression", "", Tally.Windows)]
    [InlineData(null, "", "", Tally.Windows)]
    public void A_program_is_named_by_its_file_and_a_service_by_itself(string? path, string image, string command, string expected) =>
        Assert.Equal(expected, Tally.Name(path, image, command));

    private static Tally WithApp()
    {
        var t = new Tally();
        t.Started(4, Tally.Windows);
        t.ThreadStarted(4, 40);
        t.Started(100, "exe:a");
        t.ThreadStarted(100, 1000);
        return t;
    }

    private static (long Written, long Read) Of(Tally t, string program) =>
        t.Bytes.Where(b => t.Program(b.Key.Program) == program).Select(b => b.Value).DefaultIfEmpty().Single();

    [Fact]
    public void What_Windows_writes_for_a_program_is_the_programs()
    {
        var t = WithApp();
        t.Touched(new(7, 1000), write: true, 0);
        t.Touched(new(7, 40), write: true, 0);                 // the cache being emptied
        t.Transferred(new(0, 500, 7, 40), write: true);
        t.Transferred(new(0, 30, 8, 40), write: true);         // a file no program wrote
        t.Transferred(new(0, 20, 7, 40), write: false);        // written by it, not read by it
        t.Transferred(new(0, 9, 9, 1000), write: false);       // its own read
        Assert.Equal((500, 9), Of(t, "exe:a"));
        Assert.Equal((30, 20), Of(t, Tally.Windows));
    }

    [Fact]
    public void A_file_is_forgotten_after_a_while()
    {
        var t = WithApp();
        var step = (long)Tally.Forget.TotalMilliseconds + 1;
        t.Touched(new(7, 1000), write: true, 0);
        t.Touched(new(1, 1000), write: true, step);
        t.Transferred(new(0, 1, 7, 40), write: true);
        t.Touched(new(1, 1000), write: true, step * 2);
        t.Transferred(new(0, 1, 7, 40), write: true);
        Assert.Equal(1, Of(t, "exe:a").Written);
    }

    [Fact]
    public void A_new_day_starts_from_nothing_and_still_knows_who_is_running()
    {
        var t = WithApp();
        t.Started(200, "exe:b");
        t.ThreadStarted(200, 2000);
        t.Ended(200);
        t.Transferred(new(0, 5, 0, 1000), write: true);
        t.NewDay();
        Assert.Empty(t.Bytes);
        t.Transferred(new(0, 6, 0, 1000), write: true);
        t.Transferred(new(0, 7, 0, 2000), write: true);
        Assert.Equal(6, Of(t, "exe:a").Written);
        Assert.Equal(7, Of(t, Tally.Windows).Written);
    }
}

public sealed class AppHistoryTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 31, 7, 5, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 31);
    private readonly TestDb _db = new();
    private readonly string _days;
    private readonly long _drive;

    public AppHistoryTests()
    {
        _days = Directory.CreateDirectory(Path.Combine(_db.Dir, "days")).FullName;
        _drive = HealthDb.UpsertDrive(_db.Conn, new DriveIdentity("EXAMPLE SSD", "0000_0001.", "FW1"), T0);
    }

    public void Dispose() => _db.Dispose();

    /// <summary>A STORAGE_DEVICE_DESCRIPTOR with the product at 40 and the serial at 60.</summary>
    private static string Descriptor(string product, string serial)
    {
        var b = new byte[80];
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), 80);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), 40);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(24), 60);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(28), 17);
        Encoding.ASCII.GetBytes(product, b.AsSpan(40));
        Encoding.ASCII.GetBytes(serial, b.AsSpan(60));
        return Convert.ToBase64String(b);
    }

    private static DayFile File(DateTimeOffset saved, params Row[] rows) =>
        new(Day, T0, saved, 0, [new DiskDay(Descriptor("EXAMPLE SSD", "0000_0001."), rows), new DiskDay(Descriptor("USB STICK", "9."), [new("exe:x.exe", 1, 1)])]);

    private IReadOnlyList<AppUse> Apps() => AppHistory.Over(_db.Conn, _drive, Day, Day);

    [Fact]
    public void A_file_comes_back_as_it_was_written()
    {
        var day = File(T0, new Row(@"exe:C:\A\b.exe", 5, 6));
        day.Write(_days);
        var back = DayFile.Read(DayFile.PathFor(_days, Day))!;
        Assert.Equal((day.Date, day.Since, day.Saved), (back.Date, back.Since, back.Saved));
        Assert.Equal(day.Disks[0].Rows, back.Disks[0].Rows);
        Assert.Null(DayFile.Parse("{\"version\":1}"));
        Assert.Null(DayFile.Parse("not json"));
    }

    [Fact]
    public void A_restart_carries_the_day_on()
    {
        var both = File(T0.AddHours(1), new Row("exe:a.exe", 1, 2), new Row("exe:b.exe", 3, 3)).Plus(File(T0, new Row("EXE:a.exe", 10, 20)));
        Assert.Equal([new Row("EXE:a.exe", 11, 22), new Row("exe:b.exe", 3, 3)], both.Disks[0].Rows);
        Assert.Equal(T0, both.Since);
        Assert.Equal(T0.AddHours(1), both.Saved);
    }

    [Fact]
    public void A_day_is_replaced_by_its_later_save_and_never_shrinks()
    {
        File(T0, new Row("exe:a.exe", 10, 5)).Write(_days);
        Assert.Equal(1, AppHistory.TakeIn(_db.Conn, _days));
        Assert.Equal(0, AppHistory.TakeIn(_db.Conn, _days));
        File(T0.AddMinutes(5), new Row("exe:a.exe", 30, 5)).Write(_days);
        Assert.Equal(1, AppHistory.TakeIn(_db.Conn, _days));
        Assert.Equal(30, Assert.Single(Apps()).Written);
        File(T0.AddMinutes(10), new Row("exe:a.exe", 2, 1)).Write(_days);
        AppHistory.TakeIn(_db.Conn, _days);
        Assert.Equal((30, 5), (Apps()[0].Written, Apps()[0].Read));
    }

    [Fact]
    public void One_apps_programs_are_added_together()
    {
        File(T0, new Row(@"exe:C:\Program Files\WindowsApps\Claude_1.2.3.0_x64__abc\app\claude.exe", 10, 0),
            new Row(@"exe:C:\Users\Example\.local\bin\claude.exe", 5, 0), new Row("svc:BITS", 1, 0), new Row("svc:wuauserv", 1, 0), new Row("sys:windows", 2, 0)).Write(_days);
        AppHistory.TakeIn(_db.Conn, _days, _ => null);
        Assert.Equal([("Claude", 15L), ("System and Windows Update", 2L), ("Windows", 2L)], Apps().Select(a => (a.Name, a.Written)).OrderByDescending(a => a.Written).ThenBy(a => a.Name));
    }

    [Fact]
    public void A_history_from_before_has_no_apps()
    {
        using (var cmd = _db.Conn.CreateCommand())
        {
            cmd.CommandText = "DROP TABLE app_days; DROP TABLE apps;";
            cmd.ExecuteNonQuery();
        }
        Assert.Empty(Apps());
        Assert.Null(AppHistory.First(_db.Conn));
        Assert.Empty(AppHistory.Drives(_db.Conn));
    }

    [Theory]
    [InlineData(@"exe:C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MsMpEng.exe", null, "Windows Defender")]
    [InlineData(@"exe:C:\Program Files\nodejs\node.exe", null, "Node.js")]
    [InlineData(@"exe:C:\Apps\MyTool.exe", "My Tool", "My Tool")]
    [InlineData("exe:gone.exe", null, "Gone")]
    [InlineData("sys:windows", null, "Windows")]
    [InlineData(@"exe:C:\Apps\ExampleTool.App.exe", null, "Example Tool")]
    // Several programs, one app.
    [InlineData("exe:NandWatchCollector.exe", null, "NAND Watch")]
    [InlineData(@"exe:C:\Program Files\Git\usr\bin\grep.exe", null, "Git Bash")]
    [InlineData(@"exe:C:\Program Files\Git\usr\bin\anything.exe", null, "Git Bash")]
    [InlineData(@"exe:C:\Program Files\Git\mingw64\bin\git.exe", null, "Git")]
    [InlineData(@"exe:C:\Dev\Example.Tests.exe", null, ".NET")]
    [InlineData("exe:pwsh.exe", null, "PowerShell")]
    [InlineData(@"exe:C:\Program Files (x86)\ASUS\Example\ArmouryExample.exe", null, "ASUS")]
    [InlineData(@"exe:C:\Sdk\emulator\crashpad_handler.exe", null, "Android Emulator")]
    // Windows has a find of its own, and other apps a crash handler.
    [InlineData("exe:find.exe", null, "Git Bash")]
    [InlineData(@"exe:C:\Windows\System32\find.exe", null, "Find")]
    [InlineData(@"exe:C:\Apps\Example\crashpad_handler.exe", null, "Crashpad Handler")]
    // A service by the name in Windows' Services window, its session's number aside.
    [InlineData("svc:DPS", null, "Diagnostic Policy Service")]
    [InlineData("svc:cbdhsvc_1a2b3", null, "Clipboard User Service")]
    public void An_identity_becomes_a_name(string identity, string? product, string expected) =>
        Assert.Equal(expected, AppIdentity.Resolve(identity, product).DisplayName);

    [Fact]
    public void A_group_is_one_app_that_lists_its_programs()
    {
        File(T0, new Row(@"exe:C:\Apps\NandWatch.exe", 10, 1), new Row("exe:NandWatchCollector.exe", 5, 2)).Write(_days);
        AppHistory.TakeIn(_db.Conn, _days, _ => null);
        Assert.Equal(("NAND Watch", 15), (Assert.Single(Apps()).Name, Apps()[0].Written));
        Assert.Equal(["NandWatch", "NandWatchCollector"], AppHistory.Read(_db.Conn).Rows.Select(r => r.Program).Order());
    }

    [Fact]
    public void A_group_wears_the_logo_it_borrows_also_when_renamed()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_days, "logos")).FullName;
        System.IO.File.WriteAllBytes(Path.Combine(folder, "Git.png"), []);
        var map = DiskApps.LogoMap(folder, [("Shell tools", "Git Bash")]);
        Assert.Equal(map["Git"], map["Git Bash"]);
        Assert.Equal(map["Git"], map["Shell tools"]);
        // A file of its own wins.
        System.IO.File.WriteAllBytes(Path.Combine(folder, "Git Bash.png"), []);
        Assert.EndsWith("Git Bash.png", DiskApps.LogoMap(folder, [])["Git Bash"].Path);
    }

    private void Two()
    {
        File(T0, new Row(@"exe:C:\A\alpha.exe", 10, 1), new Row(@"exe:C:\B\beta.exe", 5, 2), new Row(@"exe:C:\C\gamma.exe", 1, 1), new Row("sys:windows", 1, 1)).Write(_days);
        AppHistory.TakeIn(_db.Conn, _days, _ => null);
    }

    private string? Save(string key, AppSetting s) => AppSettings.Save(_db.Conn, key, s);

    [Fact]
    public void An_app_is_shown_as_the_owner_has_it()
    {
        Two();
        Assert.Null(Save("alpha.exe", new("  My   App ", "#AABBCC", true)));
        var app = Apps().Single(a => a.Key == "alpha.exe");
        Assert.Equal(("My App", "Alpha", true), (app.Name, app.BaseName, app.Hidden));
        Assert.Equal("#aabbcc", AppHistory.Read(_db.Conn).Colors()["My App"]);
        // Its own name back, and nothing else set: no row is kept.
        Assert.Null(Save("alpha.exe", new("Alpha")));
        Assert.Empty(AppSettings.Read(_db.Conn));
    }

    [Fact]
    public void Two_apps_never_share_a_name()
    {
        Two();
        Assert.NotNull(Save("alpha.exe", new("beta")));
        Assert.NotNull(Save("alpha.exe", new("Others")));
        Assert.NotNull(Save("alpha.exe", new(new string('x', 61))));
        Assert.NotNull(Save("alpha.exe", new(Color: "red")));
        Assert.NotNull(Save("nobody.exe", new("X")));
        Assert.Null(Save("beta.exe", new("Other name")));
        Assert.Null(Save("alpha.exe", new("Beta")));
        Assert.NotNull(Save("beta.exe", new()));   // its own name is taken now
        Assert.Null(Save("alpha.exe", new()));
        Assert.Null(Save("beta.exe", new()));
    }

    [Fact]
    public void A_merged_app_is_counted_under_the_other_and_comes_back()
    {
        Two();
        Assert.Null(Save("beta.exe", new(MergedInto: "alpha.exe")));
        Assert.Equal(15, Apps().Single(a => a.Key == "alpha.exe").Written);
        Assert.DoesNotContain(Apps(), a => a.Key == "beta.exe");
        Assert.NotNull(Save("gamma.exe", new(MergedInto: "beta.exe")));        // part of another itself
        Assert.NotNull(Save("alpha.exe", new(MergedInto: "alpha.exe")));
        Assert.NotNull(Save("sys:windows", new(MergedInto: "alpha.exe")));
        // Alpha becomes part of gamma, and takes beta along.
        Assert.Null(Save("alpha.exe", new(MergedInto: "gamma.exe")));
        Assert.Equal(16, Apps().Single(a => a.Key == "gamma.exe").Written);
        Assert.Null(Save("beta.exe", new()));
        Assert.Equal(5, Apps().Single(a => a.Key == "beta.exe").Written);
    }

    [Fact]
    public void A_day_an_app_did_nothing_is_zero_and_one_without_the_tracer_is_unknown()
    {
        HealthDb.Exec(_db.Conn, "DELETE FROM app_days;");
        void On(int day, string id) => AppHistory.Keep(_db.Conn, _drive, Day.AddDays(day), new Row(id, 5, 0), _ => null);
        On(-3, "exe:other.exe");
        On(-2, "exe:a.exe");
        On(0, "exe:other.exe");
        Assert.Equal([0, 5, null, 0], AppHistory.Read(_db.Conn).Daily("a.exe", r => r.Written, Day).Select(p => p.Value));
    }

    private static AppUse Use(string name, long written) => new(name, name, written, 0, 1, null);

    [Fact]
    public void A_heavy_day_names_the_apps_behind_it()
    {
        Assert.Equal("A and B", HeavyUse.Most([Use("A", 50), Use("B", 40), Use("C", 10)], false, 110));
        Assert.Equal("A", HeavyUse.Most([Use("A", 90), Use("B", 10)], false, 110));
        Assert.Null(HeavyUse.Most([Use("A", 40)], false, 110));                                            // seen too little of the day
        Assert.Null(HeavyUse.Most([.. Enumerable.Range(0, 10).Select(i => Use($"{i}", 10))], false, 100));   // no app stands out
    }
}
