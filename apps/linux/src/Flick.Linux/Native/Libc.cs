using System.Runtime.InteropServices;

namespace Flick.Native;

/// <summary>The libc calls .NET has no managed way to make. glibc by its versioned name: the plain libc.so is a linker script.</summary>
internal static partial class Libc
{
    private const string Library = "libc.so.6";

    /// <summary>The readable-data event of <c>poll</c>.</summary>
    public const short PollIn = 1;

    /// <summary>One entry of the <c>poll</c> array (<c>struct pollfd</c>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PollFd(int fd, short events, short revents)
    {
        /// <summary>The descriptor to watch.</summary>
        public int Fd = fd;

        /// <summary>The events asked for.</summary>
        public short Events = events;

        /// <summary>The events that happened.</summary>
        public short Revents = revents;
    }

    /// <summary>Waits up to <paramref name="timeoutMs"/> for the descriptor; the count of ready descriptors, or -1.</summary>
    [LibraryImport(Library, EntryPoint = "poll")]
    public static partial int Poll(ref PollFd fds, nuint count, int timeoutMs);

    /// <summary>Sends <paramref name="signal"/> to process <paramref name="pid"/>; 0, or -1 with the error in <see cref="System.Runtime.InteropServices.Marshal.GetLastPInvokeError"/>.</summary>
    [LibraryImport(Library, EntryPoint = "kill", SetLastError = true)]
    public static partial int Kill(int pid, int signal);

    /// <summary>The effective user id of this process.</summary>
    [LibraryImport(Library, EntryPoint = "geteuid")]
    public static partial uint EffectiveUserId();
}
