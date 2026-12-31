using System.Runtime.InteropServices;

namespace Angelia.NET.Agent.Configuration;

/// <summary>Asks the kernel what this process may do with a file, so owner, groups and access lists all count.</summary>
internal static partial class FileAccessCheck
{
    private const int ExecuteOk = 1;

    public static bool CanExecute(string path) => Access(path, ExecuteOk) == 0;

    [LibraryImport("libc", EntryPoint = "access", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Access(string path, int mode);
}
