using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NandWatch.AppTracer;

/// <summary>
/// <c>NandWatchAppTracer.exe --out &lt;folder&gt;</c>: how much each program
/// writes to and reads from each disk, one file a day in the folder, until stopped.
/// </summary>
/// <remarks>
/// <para>Run as SYSTEM by the "NAND Watch App Tracer" task; its arguments are
/// fixed when an administrator registers the task, and it reads nothing a user
/// can write. The collector, which is not elevated, takes the files in.</para>
/// <para><b>What it keeps</b>: program paths, service names and byte counts.
/// Never a file's name, and of a command line only a service's name.</para>
/// <para>Saved every five minutes, on the minutes that divide by five, so the
/// hourly collection at seven past finds a save two minutes old.</para>
/// </remarks>
public static class Program
{
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const uint QueryLimitedInformation = 0x1000;
    private const int SystemProcess = 4;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, [Out] char[] name, ref int size);

    private static readonly Lock Gate = new();
    private static readonly Tally Tally = new();
    private static readonly Dictionary<int, string?> Disks = [];
    private static readonly char[] PathBuffer = new char[1024];

    private static string _folder = "";
    private static DateOnly _day;
    private static DateTimeOffset _since;
    private static DayFile? _earlier;
    private static long _lostBefore;

    public static int Main(string[] args)
    {
        var i = Array.IndexOf(args, "--out");
        if (i < 0 || i + 1 >= args.Length) return 2;
        _folder = Path.GetFullPath(args[i + 1]);
        Directory.CreateDirectory(_folder);
        var log = Path.Combine(_folder, "tracer.log");
        try
        {
            StartDay(DateOnly.FromDateTime(DateTime.Now));
            using var trace = new Trace(OnEvent);
            using var timer = new Timer(_ => Tick(trace), null, NextMinute(), Timeout.InfiniteTimeSpan);
            _timer = timer;
            using var stop = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => { lock (Gate) Save(trace); });
            Trace.Run();
            lock (Gate) Save(trace);
            return 0;
        }
        catch (Exception ex)
        {
            // Only the last failure is kept: the task starts it again within the hour.
            File.WriteAllText(log, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} {ex}");
            return 1;
        }
    }

    private static Timer? _timer;

    private static TimeSpan NextMinute() => TimeSpan.FromSeconds(60 - DateTime.Now.TimeOfDay.TotalSeconds % 60 + 0.5);

    private static void Tick(Trace trace)
    {
        lock (Gate)
        {
            var now = DateTime.Now;
            var today = DateOnly.FromDateTime(now);
            if (today != _day)
            {
                Save(trace);
                Tally.NewDay();
                _lostBefore = trace.Lost;
                StartDay(today);
            }
            else if (now.Minute % 5 == 0) Save(trace);
        }
        _timer?.Change(NextMinute(), Timeout.InfiniteTimeSpan);
    }

    private static void StartDay(DateOnly day)
    {
        _day = day;
        _since = DateTimeOffset.UtcNow;
        _earlier = DayFile.Read(DayFile.PathFor(_folder, day));
        // A disk number can name another disk after one is unplugged.
        Disks.Clear();
        DayFile.Prune(_folder, day);
    }

    private static void Save(Trace trace)
    {
        var disks = Tally.Bytes.GroupBy(b => b.Key.Disk)
            .Select(g => (Descriptor: Disks.GetValueOrDefault(g.Key), Rows: g))
            .Where(g => g.Descriptor is not null)
            .Select(g => new DiskDay(g.Descriptor!, [.. g.Rows.Select(r => new Row(Tally.Program(r.Key.Program), r.Value.Written, r.Value.Read))]))
            .ToList();
        try { new DayFile(_day, _since, DateTimeOffset.UtcNow, Math.Max(0, trace.Lost - _lostBefore), disks).Plus(_earlier).Write(_folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Being read, or the disk is full: the next save holds everything this one did.
        }
    }

    private static void OnEvent(in Guid type, byte opcode, byte version, ReadOnlySpan<byte> data)
    {
        if (type == KernelEvents.FileIo)
        {
            if (opcode is not (KernelEvents.FileRead or KernelEvents.FileWrite) || KernelEvents.File(data, version) is not { } access) return;
            lock (Gate) Tally.Touched(access, opcode == KernelEvents.FileWrite, Environment.TickCount64);
        }
        else if (type == KernelEvents.DiskIo)
        {
            if (opcode is not (KernelEvents.DiskRead or KernelEvents.DiskWrite) || KernelEvents.Disk(data, version) is not { } transfer) return;
            lock (Gate)
            {
                if (!Disks.ContainsKey(transfer.Disk)) Disks[transfer.Disk] = Descriptor(transfer.Disk);
                Tally.Transferred(transfer, opcode == KernelEvents.DiskWrite);
            }
        }
        else if (type == KernelEvents.Thread)
        {
            if (opcode is not (KernelEvents.Start or KernelEvents.AlreadyRunning) || KernelEvents.ThreadStart(data) is not { } thread) return;
            lock (Gate) Tally.ThreadStarted(thread.Process, thread.Thread);
        }
        else if (type == KernelEvents.Process)
        {
            if (opcode is not (KernelEvents.Start or KernelEvents.End or KernelEvents.AlreadyRunning) || KernelEvents.ProcessStarted(data, version) is not { } process) return;
            if (opcode == KernelEvents.End)
            {
                lock (Gate) Tally.Ended(process.Id);
                return;
            }
            var name = process.Id is 0 or SystemProcess ? Tally.Windows : Tally.Name(PathOf(process.Id), process.Image, process.CommandLine);
            lock (Gate) Tally.Started(process.Id, name);
        }
    }

    /// <summary>A running process's program file; null when it has none (the registry's) or has ended.</summary>
    private static string? PathOf(int id)
    {
        var process = OpenProcess(QueryLimitedInformation, false, id);
        if (process == IntPtr.Zero) return null;
        try
        {
            var size = PathBuffer.Length;
            return QueryFullProcessImageNameW(process, 0, PathBuffer, ref size) ? new string(PathBuffer, 0, size) : null;
        }
        finally { CloseHandle(process); }
    }

    /// <summary>Windows' device descriptor for a disk, as the RST reader reports it; null when Windows gives none.</summary>
    private static string? Descriptor(int disk)
    {
        using var device = CreateFile($@"\\.\PhysicalDrive{disk}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (device.IsInvalid) return null;
        // STORAGE_PROPERTY_QUERY: StorageDeviceProperty (0), PropertyStandardQuery (0).
        var reply = new byte[1024];
        return DeviceIoControl(device, IoctlStorageQueryProperty, new byte[12], 12, reply, reply.Length, out var got, IntPtr.Zero) && got >= 36
            ? Convert.ToBase64String(reply, 0, got) : null;
    }
}
