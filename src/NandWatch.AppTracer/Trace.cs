using System.ComponentModel;
using System.Runtime.InteropServices;

namespace NandWatch.AppTracer;

/// <summary>
/// A real-time kernel trace of its own (Windows 8 and later allow several):
/// disk transfers, file reads and writes, and which process and thread is
/// which. Listening is all it does; nothing in this API can change a disk.
/// </summary>
public sealed unsafe class Trace : IDisposable
{
    public const string Name = "NAND Watch App Tracer";

    /// <summary>One event: its class, its kind, its version, and its bytes, valid only during the call.</summary>
    public delegate void Handler(in Guid type, byte opcode, byte version, ReadOnlySpan<byte> data);

    private const uint FlagProcess = 0x1, FlagThread = 0x2, FlagDiskIo = 0x100, FlagFileIoInit = 0x04000000;
    private const uint RealTime = 0x100, SystemLogger = 0x02000000, EventRecord = 0x10000000;
    private const uint ControlQuery = 0, ControlStop = 1;
    private const int PropertiesSize = 120, NameRoom = 512;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint StartTraceW(out ulong session, string name, byte* properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint ControlTraceW(ulong session, string? name, byte* properties, uint control);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern ulong OpenTraceW(byte* logfile);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern uint ProcessTrace(ulong* handles, uint count, void* start, void* end);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern uint CloseTrace(ulong handle);

    private static Handler? _handler;
    private static Exception? _failure;
    private readonly ulong _session;

    /// <param name="handler">Called for every event, on the thread in <see cref="Run"/>.</param>
    public Trace(Handler handler)
    {
        _handler = handler;
        // One left by a run that was killed: a session outlives its process.
        Control(0, Name, ControlStop);
        var p = stackalloc byte[PropertiesSize + NameRoom];
        Fill(p);
        *(uint*)(p + 48) = 64;                                                  // BufferSize, KB
        *(uint*)(p + 52) = (uint)Math.Max(32, Environment.ProcessorCount * 2);  // MinimumBuffers
        *(uint*)(p + 56) = 256;                                                 // MaximumBuffers: 16 MB, only in a burst
        *(uint*)(p + 64) = RealTime | SystemLogger;                             // LogFileMode
        *(uint*)(p + 68) = 2;                                                   // FlushTimer, seconds
        *(uint*)(p + 72) = FlagProcess | FlagThread | FlagDiskIo | FlagFileIoInit;
        var error = StartTraceW(out _session, Name, p);
        if (error != 0) throw new Win32Exception((int)error);
    }

    private static void Fill(byte* p)
    {
        new Span<byte>(p, PropertiesSize + NameRoom).Clear();
        *(uint*)p = PropertiesSize + NameRoom;    // Wnode.BufferSize
        *(uint*)(p + 40) = 1;                     // Wnode.ClientContext: the performance counter
        *(uint*)(p + 44) = 0x00020000;            // Wnode.Flags: WNODE_FLAG_TRACED_GUID
        *(uint*)(p + 116) = PropertiesSize;       // LoggerNameOffset
    }

    private static uint Control(ulong session, string? name, uint control, byte* p = null)
    {
        var own = stackalloc byte[PropertiesSize + NameRoom];
        if (p is null) p = own;
        Fill(p);
        return ControlTraceW(session, name, p, control);
    }

    /// <summary>Events Windows dropped since the trace began, because they came faster than they were read.</summary>
    public long Lost
    {
        get
        {
            var p = stackalloc byte[PropertiesSize + NameRoom];
            return Control(_session, null, ControlQuery, p) == 0 ? *(uint*)(p + 88) + (long)*(uint*)(p + 100) : 0;
        }
    }

    /// <summary>Hands events over until the trace is stopped.</summary>
    public static void Run()
    {
        // EVENT_TRACE_LOGFILEW, by offset: 448 bytes on 64-bit Windows.
        var log = stackalloc byte[448];
        new Span<byte>(log, 448).Clear();
        fixed (char* name = Name)
        {
            *(char**)(log + 8) = name;                        // LoggerName
            *(uint*)(log + 28) = RealTime | EventRecord;      // ProcessTraceMode
            *(delegate* unmanaged<byte*, void>*)(log + 424) = &OnEvent;
            var handle = OpenTraceW(log);
            if (handle is ulong.MaxValue or 0xFFFFFFFF) throw new Win32Exception(Marshal.GetLastPInvokeError());
            var error = ProcessTrace(&handle, 1, null, null);
            CloseTrace(handle);
            if (_failure is { } why) throw new InvalidOperationException("An event could not be handled.", why);
            if (error != 0) throw new Win32Exception((int)error);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnEvent(byte* record)
    {
        // An exception must not cross into Windows' code. The first is kept, and ends the run.
        if (_failure is not null) return;
        try
        {
            // EVENT_RECORD: the provider at 24, the version at 42, the opcode at 45, the data's length at 86 and address at 96.
            _handler!(in *(Guid*)(record + 24), record[45], record[42], new ReadOnlySpan<byte>(*(byte**)(record + 96), *(ushort*)(record + 86)));
        }
        catch (Exception ex)
        {
            _failure = ex;
            Control(0, Name, ControlStop);
        }
    }

    public void Dispose() => Control(_session, null, ControlStop);
}
