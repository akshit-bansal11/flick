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
    private const int DupCloseOnExec = 1030; // F_DUPFD_CLOEXEC
    private const int CloseOnExec = 1; // FD_CLOEXEC

    /// <summary>
    /// Held by every process start under Record, and around the whole hand-over (make inheritable, start, close), so no other child
    /// started from here can inherit the screen-capture fd. ponytail: spawns elsewhere in the app do not take it; a launch in that
    /// millisecond window could inherit the fd. Route Exec and Launcher through it if that matters.
    /// </summary>
    public static Lock Spawn { get; } = new();

    /// <summary>A copy of <paramref name="handle"/> at a fresh number, still close-on-exec; null when <c>fcntl</c> failed.</summary>
    public static SafeFileHandle? Duplicate(SafeFileHandle handle)
    {
        var fd = Fcntl(Number(handle), DupCloseOnExec, 0);
        return fd < 0 ? null : new SafeFileHandle(fd, ownsHandle: true);
    }

    /// <summary>
    /// Under <see cref="Spawn"/>: makes <paramref name="fd"/> inheritable with <paramref name="inherit"/>, runs <paramref name="start"/>, and
    /// closes <paramref name="fd"/> whatever happens, so it is inheritable only for that one start.
    /// </summary>
    public static T HandOver<T>(SafeFileHandle fd, Func<SafeFileHandle, bool> inherit, Func<T> start)
    {
        lock (Spawn)
        {
            try
            {
                return inherit(fd) ? start() : throw new RecordStartException(RecordError.Failed("the screen share could not be handed to GStreamer"));
            }
            finally
            {
                fd.Dispose();
            }
        }
    }

    /// <summary><see cref="Exec.Run"/> under <see cref="Spawn"/>.</summary>
    public static ExecResult? Run(string file, IReadOnlyList<string> arguments)
    {
        lock (Spawn)
        {
            return Exec.Run(file, arguments);
        }
    }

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
