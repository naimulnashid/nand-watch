namespace NandWatch.AppTracer;

/// <summary>
/// Whose bytes each disk transfer was. Knows which thread is whose, which
/// program last wrote and last read each file, and adds up a day's bytes for
/// each disk and program.
/// </summary>
/// <remarks>
/// <para><b>Windows does most disk work itself</b>: a program writes to the
/// cache, and a system thread writes the cache to disk moments later. Counted
/// as they come, 72% of writes were "System" (measured 2026-12-31). A transfer
/// by Windows is therefore given to the program that last wrote that file, or
/// last read it for a read; that left 29%. What remains is Windows' own: the
/// file system's records, the registry, shadow copies, the page file.</para>
/// <para><b>A file's key is reused once the file is closed</b>, so what is
/// known of one is forgotten after <see cref="Forget"/>: between one and two
/// of them, which bounds the memory too.</para>
/// </remarks>
public sealed class Tally
{
    /// <summary>Bytes no program could be named for, and Windows' own.</summary>
    public const string Windows = "sys:windows";

    public static readonly TimeSpan Forget = TimeSpan.FromMinutes(5);
    private const int MostFiles = 50_000;

    private readonly Dictionary<int, int> _processOf = [];
    private readonly Dictionary<int, int> _programOf = [];
    private readonly List<string> _programs = [Windows];
    private readonly Dictionary<string, int> _index = new(StringComparer.OrdinalIgnoreCase) { [Windows] = 0 };
    private readonly HashSet<int> _ended = [];
    private Dictionary<ulong, int> _wrote = [], _wroteBefore = [], _read = [], _readBefore = [];
    private long _turned;

    /// <summary>Written and read, by disk number and program.</summary>
    public Dictionary<(int Disk, int Program), (long Written, long Read)> Bytes { get; private set; } = [];

    public string Program(int index) => _programs[index];

    public void Started(int process, string program)
    {
        if (!_index.TryGetValue(program, out var i))
        {
            _index[program] = i = _programs.Count;
            _programs.Add(program);
        }
        _programOf[process] = i;
        _ended.Remove(process);
    }

    /// <summary>Its last writes may still be on their way to the disk, so it is let go only with the day.</summary>
    public void Ended(int process) => _ended.Add(process);

    public void ThreadStarted(int process, int thread) => _processOf[thread] = process;

    private int Of(int thread) => _processOf.TryGetValue(thread, out var process) ? _programOf.GetValueOrDefault(process) : 0;

    public void Touched(FileAccess access, bool write, long tick)
    {
        if (tick - _turned > (long)Forget.TotalMilliseconds || _wrote.Count > MostFiles || _read.Count > MostFiles)
        {
            (_wroteBefore, _wrote) = (_wrote, []);
            (_readBefore, _read) = (_read, []);
            _turned = tick;
        }
        var program = Of(access.Thread);
        // Windows' own access is the cache being filled or emptied: it says nothing about whose file it is.
        if (program != 0 && access.File != 0) (write ? _wrote : _read)[access.File] = program;
    }

    public void Transferred(DiskTransfer t, bool write)
    {
        var program = Of(t.Thread);
        if (program == 0)
        {
            var (now, before) = write ? (_wrote, _wroteBefore) : (_read, _readBefore);
            if (!now.TryGetValue(t.File, out program)) before.TryGetValue(t.File, out program);
        }
        var had = Bytes.GetValueOrDefault((t.Disk, program));
        Bytes[(t.Disk, program)] = write ? (had.Written + t.Bytes, had.Read) : (had.Written, had.Read + t.Bytes);
    }

    /// <summary>
    /// A new day: the totals start again. Programs no process runs any more
    /// are let go with them, or a year of installers' names would stay in memory.
    /// </summary>
    public void NewDay()
    {
        Bytes = [];
        var running = _programOf.Where(p => !_ended.Contains(p.Key)).ToDictionary(p => p.Key, p => _programs[p.Value]);
        _programs.RemoveRange(1, _programs.Count - 1);
        _index.Clear();
        _index[Windows] = 0;
        _programOf.Clear();
        _ended.Clear();
        foreach (var (process, program) in running) Started(process, program);
        foreach (var thread in _processOf.Where(t => !_programOf.ContainsKey(t.Value)).Select(t => t.Key).ToList()) _processOf.Remove(thread);
        _wrote = [];
        _wroteBefore = [];
        _read = [];
        _readBefore = [];
    }

    /// <summary>
    /// What a program is called in the report: its path; for a service, the
    /// service, since dozens share one svchost.exe; for one already gone, its
    /// file name. Nothing else of a command line is ever kept.
    /// </summary>
    public static string Name(string? path, string image, string commandLine)
    {
        // The registry and compressed memory are processes with a name and no file.
        if (path?.Contains('\\') != true) path = null;
        var file = path ?? image;
        if (file.Length == 0) return Windows;
        if (file.EndsWith("svchost.exe", StringComparison.OrdinalIgnoreCase))
        {
            var at = commandLine.IndexOf(" -s ", StringComparison.Ordinal);
            if (at >= 0)
            {
                var service = commandLine[(at + 4)..].TrimStart().Split(' ', 2)[0];
                if (service.Length > 0) return "svc:" + service;
            }
        }
        return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path is not null ? "exe:" + file : Windows;
    }
}
