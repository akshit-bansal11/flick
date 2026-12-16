using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Flick.Platform;

/// <summary>
/// Hands a descriptor to a child process. .NET opens every descriptor close-on-exec and does not pass any to a child, so the PipeWire
/// remote fd from the portal is made inheritable with <c>fcntl</c> just before the encoder starts; the child then has it at the same number.
/// </summary>
internal static partial class Fd
{
    private const int GetFlags = 1; // F_GETFD
    private const int SetFlags = 2; // F_SETFD
    private const int CloseOnExec = 1; // FD_CLOEXEC

    /// <summary>The descriptor number of <paramref name="handle"/>.</summary>
    public static int Number(SafeFileHandle handle) => (int)handle.DangerousGetHandle();

    /// <summary>Clears close-on-exec on <paramref name="handle"/>. False when <c>fcntl</c> failed.</summary>
    public static bool Inherit(SafeFileHandle handle)
    {
        var fd = Number(handle);
        var flags = Fcntl(fd, GetFlags, 0);
        return flags >= 0 && Fcntl(fd, SetFlags, flags & ~CloseOnExec) == 0;
    }

    /// <summary>Whether close-on-exec is set on <paramref name="handle"/>; null when <c>fcntl</c> failed.</summary>
    public static bool? ClosesOnExec(SafeFileHandle handle)
    {
        var flags = Fcntl(Number(handle), GetFlags, 0);
        return flags < 0 ? null : (flags & CloseOnExec) != 0;
    }

    // fcntl is variadic; on x86-64 and AArch64 Linux a third int argument is passed as a plain one.
    [LibraryImport("libc.so.6", EntryPoint = "fcntl", SetLastError = true)]
    private static partial int Fcntl(int fd, int command, int argument);
}
