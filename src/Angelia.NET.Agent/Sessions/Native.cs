using System.Runtime.InteropServices;

namespace Angelia.NET.Agent.Sessions;

/// <summary>The few calls into Linux that .NET has no API for.</summary>
internal static partial class Native
{
    public const int SigKill = 9;
    public const int SigTerm = 15;

    private const int SigInt = 2;
    private const int SigQuit = 3;
    private const int SigPipe = 13;
    private const int SigTstp = 20;
    private const nint Default = 0;
    private const nint Ignore = 1;
    private const int SetChildSubreaper = 36;
    private const int NoHang = 1;
    private const int CurrentFolder = -100;
    private const uint StatxInode = 0x100;

    /// <summary>Makes this process the parent of every descendant whose own parent ends.</summary>
    public static void BecomeSubreaper()
    {
        if (Prctl(SetChildSubreaper, 1, 0, 0, 0) != 0)
        {
            throw new InvalidOperationException("prctl failed: " + Marshal.GetLastPInvokeErrorMessage());
        }
    }

    /// <summary>Starts <paramref name="path"/> as a child on the same terminal. Gives its process id, or why that failed.</summary>
    public static (int Pid, string? Error) Spawn(string path, IEnumerable<string> arguments, IEnumerable<string> environment)
    {
        // The .NET runtime ignores SIGPIPE, and unlike a handler that would stay so in the new program.
        _ = Signal(SigPipe, Default);
        var error = PosixSpawn(out var pid, path, 0, 0, [path, .. arguments, null], [.. environment, null]);
        return error == 0 ? (pid, null) : (0, Marshal.GetPInvokeErrorMessage(error));
    }

    /// <summary>Keeps this process alive when someone types Ctrl-C and the like in the terminal: that is for its child.</summary>
    public static void IgnoreKeys()
    {
        foreach (var signal in (int[])[SigInt, SigQuit, SigTstp])
        {
            _ = Signal(signal, Ignore);
        }
    }

    /// <summary>The process id of a child that ended, 0 when none has and <paramref name="block"/> is false, and -1 without children.</summary>
    public static int WaitForChild(bool block) => WaitPid(-1, out _, block ? 0 : NoHang);

    [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
    public static partial int Kill(int pid, int signal);

    /// <summary>Gives a file a second name. Not 0 when that failed.</summary>
    [LibraryImport("libc", EntryPoint = "link", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    public static partial int Link(string path, string second);

    /// <summary>Whether two names in one file system are the same file. False when one of them is not there.</summary>
    public static bool IsSameFile(string path, string second) => Inode(path) is { } inode && inode == Inode(second);

    /// <summary>The path without symbolic links, or null when it does not exist.</summary>
    [LibraryImport("libc", EntryPoint = "realpath", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    public static partial string? RealPath(string path, nint buffer = 0);

    private static ulong? Inode(string path)
    {
        // struct statx, which is the same on every architecture: 256 bytes, with the number of the file at 32.
        Span<byte> file = stackalloc byte[256];
        return Statx(CurrentFolder, path, 0, StatxInode, file) == 0 ? BitConverter.ToUInt64(file[32..]) : null;
    }

    [LibraryImport("libc", EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int Statx(int folder, string path, int flags, uint mask, Span<byte> file);

    [LibraryImport("libc", EntryPoint = "posix_spawn", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int PosixSpawn(out int pid, string path, nint fileActions, nint attributes, string?[] arguments, string?[] environment);

    [LibraryImport("libc", EntryPoint = "waitpid", SetLastError = true)]
    private static partial int WaitPid(int pid, out int status, int options);

    [LibraryImport("libc", EntryPoint = "prctl", SetLastError = true)]
    private static partial int Prctl(int option, nuint argument2, nuint argument3, nuint argument4, nuint argument5);

    [LibraryImport("libc", EntryPoint = "signal")]
    private static partial nint Signal(int signal, nint handler);
}
