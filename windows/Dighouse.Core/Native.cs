using System.Runtime.InteropServices;

namespace Dighouse;

/// Linux's own C library, for what .NET does not say there: a file's inode and link count (stat) and when it came to be
/// (statx). An older C library may not have them (stat from glibc 2.33, statx from 2.28): callers fall back. Tests stand
/// in for them.
public static class Native
{
    public static Func<string, byte[], int> Stat = stat;
    public static Func<int, string, int, uint, byte[], int> Statx = statx;

    [DllImport("libc", SetLastError = true)]
    static extern int stat(string path, byte[] record);

    [DllImport("libc", SetLastError = true)]
    static extern int statx(int folder, string path, int flags, uint mask, byte[] record);

    /// Whether a native call failed only because this system's C library lacks it.
    public static bool Missing(Exception e) => e is EntryPointNotFoundException or DllNotFoundException;
}
