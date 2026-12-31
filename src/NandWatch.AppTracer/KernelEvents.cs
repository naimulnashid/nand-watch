using System.Buffers.Binary;
using System.Text;

namespace NandWatch.AppTracer;

/// <summary>One finished disk transfer. <c>File</c> is the kernel's key for the file, the same one <see cref="FileAccess"/> carries.</summary>
public readonly record struct DiskTransfer(int Disk, uint Bytes, ulong File, int Thread);

/// <summary>A program asking to read or write a file, whether or not a disk is touched for it.</summary>
public readonly record struct FileAccess(ulong File, int Thread);

public readonly record struct ProcessStart(int Id, string Image, string CommandLine);

/// <summary>
/// The kernel's trace events, laid out as evntrace's classes DiskIo, FileIo,
/// Thread and Process define them for 64-bit Windows. Each reader returns
/// null for a version or length it does not know: an event left out is a gap,
/// one misread is a wrong figure.
/// </summary>
/// <remarks>Plain byte parsing, so the tests pin it on any OS.</remarks>
public static class KernelEvents
{
    public static readonly Guid DiskIo = new("3d6fa8d4-fe05-11d0-9dda-00c04fd7ba7c");
    public static readonly Guid FileIo = new("90cbdc39-4a3e-11d1-84f4-0000f80464e3");
    public static readonly Guid Thread = new("3d6fa8d1-fe05-11d0-9dda-00c04fd7ba7c");
    public static readonly Guid Process = new("3d6fa8d0-fe05-11d0-9dda-00c04fd7ba7c");

    public const byte DiskRead = 10, DiskWrite = 11, FileRead = 67, FileWrite = 68;

    /// <summary>A process or thread that started or ended, or that was running when the trace began.</summary>
    public const byte Start = 1, End = 2, AlreadyRunning = 3;

    /// <summary>DiskIo_TypeGroup1: disk, flags, bytes, reserved, offset, file, request, time, thread.</summary>
    public static DiskTransfer? Disk(ReadOnlySpan<byte> d, byte version) =>
        version < 3 || d.Length < 52 ? null : new DiskTransfer(
            BinaryPrimitives.ReadInt32LittleEndian(d), BinaryPrimitives.ReadUInt32LittleEndian(d[8..]),
            BinaryPrimitives.ReadUInt64LittleEndian(d[24..]), BinaryPrimitives.ReadInt32LittleEndian(d[48..]));

    /// <summary>FileIo_ReadWrite: offset, request, file object, file key, thread, size.</summary>
    public static FileAccess? File(ReadOnlySpan<byte> d, byte version) =>
        version < 3 || d.Length < 40 ? null : new FileAccess(
            BinaryPrimitives.ReadUInt64LittleEndian(d[24..]), BinaryPrimitives.ReadInt32LittleEndian(d[32..]));

    /// <summary>Thread_TypeGroup1: the process, then the thread.</summary>
    public static (int Process, int Thread)? ThreadStart(ReadOnlySpan<byte> d) =>
        d.Length < 8 ? null : (BinaryPrimitives.ReadInt32LittleEndian(d), BinaryPrimitives.ReadInt32LittleEndian(d[4..]));

    /// <summary>Process_TypeGroup1: fixed fields, the user's SID, the image's file name, the command line.</summary>
    public static ProcessStart? ProcessStarted(ReadOnlySpan<byte> d, byte version)
    {
        if (version < 3 || d.Length < 36) return null;
        var id = BinaryPrimitives.ReadInt32LittleEndian(d[8..]);
        var at = version >= 4 ? 36 : 32;
        if (d.Length < at + 4) return new ProcessStart(id, "", "");
        // A TOKEN_USER (two pointers) and a SID of 8 bytes and 4 for each part, or a zero for none.
        if (BinaryPrimitives.ReadUInt32LittleEndian(d[at..]) == 0) at += 4;
        else if (d.Length > at + 17) at += 16 + 8 + 4 * d[at + 17];
        if (at >= d.Length) return new ProcessStart(id, "", "");

        var rest = d[at..];
        var end = rest.IndexOf((byte)0);
        if (end < 0) return new ProcessStart(id, "", "");
        var image = Encoding.Latin1.GetString(rest[..end]);
        rest = rest[(end + 1)..];
        var length = 0;
        while (length + 1 < rest.Length && (rest[length] | rest[length + 1]) != 0) length += 2;
        return new ProcessStart(id, image, Encoding.Unicode.GetString(rest[..length]));
    }
}
