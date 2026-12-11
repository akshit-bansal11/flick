using System.Runtime.InteropServices;
using Flick.Native;

namespace Flick.Platform;

/// <summary>
/// Clipboard history's X11 side (PLAN-linux "Platform APIs per feature"). <see cref="Watch"/> asks the XFixes extension for an event each
/// time the CLIPBOARD selection gets a new owner, on a thread of its own that exists only while the feature is on. <see cref="Read"/>
/// asks the owner for its TARGETS first: content offered with a concealed-content hint (KDE's password-manager hint, which KeePassXC and
/// KWallet set, or the nspasteboard concealed type) is excluded and its text never read; Flick's own copies are excluded too. Not used on
/// Wayland, where an XWayland client sees no other client's clipboard changes.
/// </summary>
/// <param name="self">A window of Flick's own Avalonia connection (the bar), 0 when unknown: its clipboard window shares the client id.</param>
internal sealed partial class X11ClipboardWatch(nuint self = 0) : IClipboardWatch
{
    /// <summary>The targets that mark clipboard content as concealed.</summary>
    internal static readonly string[] ConcealedTargets = ["x-kde-passwordManagerHint", "application/x-nspasteboard-concealed-type"];

    private const string Xfixes = "libXfixes.so.3";

    // Xfixes.h: XFixesSetSelectionOwnerNotifyMask, and XFixesSelectionNotify is event 0 of the extension.
    private const nuint SetSelectionOwnerNotifyMask = 1;

    // XFixesSelectionNotifyEvent on LP64: owner 48, selection_timestamp 72.
    private const int OwnerOffset = 48;
    private const int SelectionTimeOffset = 72;

    // The running watcher, whose XFixes events stamp each read; null while the feature is off.
    private volatile Watcher? watcher;

    /// <inheritdoc />
    public IDisposable Watch(Action onChange)
    {
        var started = Watcher.Start(onChange);
        watcher = started;
        return started;
    }

    /// <inheritdoc />
    public ClipContent? Read()
    {
        try
        {
            return watcher is { } current ? ReadCore(current, self) : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Whether any of <paramref name="offered"/> (the owner's TARGETS) is one of <paramref name="concealed"/>; 0 entries are atoms nobody interned.</summary>
    internal static bool Conceals(ReadOnlySpan<nuint> offered, IReadOnlyList<nuint> concealed)
    {
        foreach (var atom in concealed)
        {
            if (atom != 0 && offered.Contains(atom))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The program behind a clipboard owner window: its <c>WM_CLASS</c> class name, else the name of its <c>_NET_WM_PID</c>, else empty.</summary>
    internal static string App(IWindowProperties properties, nuint owner, int pid)
    {
        if (properties.Text(owner, "WM_CLASS") is { } names && names.Split('\0', StringSplitOptions.RemoveEmptyEntries) is [_, var name, ..])
        {
            return name;
        }

        return pid > 0 ? X11Windows.ProgramOf(pid) : string.Empty;
    }

    /// <summary>
    /// Whether two windows belong to the same X client: resource ids are the client's base plus bits within the server's
    /// <paramref name="mask"/>. Avalonia makes its clipboard window, which has no <c>_NET_WM_PID</c>, on the bar's connection.
    /// </summary>
    internal static bool SameClient(nuint window, nuint other, nuint mask) => window != 0 && other != 0 && mask != 0 && (window & ~mask) == (other & ~mask);

    /// <summary>
    /// Runs <paramref name="read"/> between two stamps from the watcher's XFixes events (how many arrived, the last owner and the server
    /// time it took the selection at) and keeps its answer only when both are equal and name an owner. Anything copied during the read,
    /// even by the same owner (a password manager copying again after the concealed check passed for the previous item), sends a new
    /// event and is dropped: fail closed. The owner is never asked for TIMESTAMP, so xclip and GLFW apps (kitty, Alacritty) are recorded.
    /// </summary>
    internal static T? Unchanged<T>(Func<(long Events, nuint Owner, nuint Time)> stamp, Func<T?> read)
        where T : class
    {
        var before = stamp();
        if (before.Events == 0 || before.Owner == 0)
        {
            return null;
        }

        return read() is { } got && stamp() == before ? got : null;
    }

    private static ClipContent? ReadCore(Watcher current, nuint self)
    {
        var display = X11.Open();
        if (display == 0)
        {
            return null;
        }

        try
        {
            var properties = new X11Windows.X11Properties(display);
            var clipboard = properties.Atom("CLIPBOARD");
            return Unchanged(current.Stamp, () => ReadItem(display, properties, clipboard, self));
        }
        finally
        {
            X11.Close(display);
        }
    }

    // The current clipboard item; an excluded one (concealed, or Flick's own copy) is never read. Blocking.
    private static ClipContent? ReadItem(nint display, X11Windows.X11Properties properties, nuint clipboard, nuint self)
    {
        var owner = XGetSelectionOwner(display, clipboard);
        if (owner == 0)
        {
            return null;
        }

        var pid = properties.Values(owner, "_NET_WM_PID") is [var p, ..] && p <= (nuint)int.MaxValue ? (int)p : 0;
        if ((pid != 0 && pid == Environment.ProcessId) || SameClient(owner, self, X11.ResourceMask(display)))
        {
            return new ClipContent(null, string.Empty, true);
        }

        // Atoms nobody interned yet cannot be on offer: asked with only-if-exists, they come back 0 and match nothing.
        var concealed = ConcealedTargets.Select(name => XInternAtom(display, name, 1)).ToList();
        // Fails closed: content whose TARGETS cannot be read is not recorded, since it cannot be shown to be unconcealed.
        if (PrimarySelection.Convert(display, clipboard, properties.Atom("TARGETS")) is not { Format: 32 } targets
            || Conceals(MemoryMarshal.Cast<byte, nuint>(targets.Bytes), concealed))
        {
            return new ClipContent(null, string.Empty, true);
        }

        // A copy between the TARGETS and text reads would pair new text with old TARGETS: Unchanged drops it.
        return PrimarySelection.Utf8(display, clipboard) is { } text ? new ClipContent(text, App(properties, owner, pid), false) : null;
    }

    // Invariant for the calls below: each runs on a connection from X11.Open; none hands back memory.
    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nuint XInternAtom(nint display, string name, int onlyIfExists);

    [LibraryImport("libX11.so.6")]
    private static partial nuint XGetSelectionOwner(nint display, nuint selection);

    [LibraryImport("libX11.so.6")]
    private static partial int XEventsQueued(nint display, int mode);

    [LibraryImport(Xfixes)]
    private static partial int XFixesQueryExtension(nint display, out int eventBase, out int errorBase);

    [LibraryImport(Xfixes)]
    private static partial int XFixesQueryVersion(nint display, ref int major, ref int minor);

    [LibraryImport(Xfixes)]
    private static partial void XFixesSelectSelectionInput(nint display, nuint window, nuint selection, nuint eventMask);

    /// <summary>The watcher thread and its own display connection; <see cref="Dispose"/> stops and joins it.</summary>
    private sealed class Watcher : IDisposable
    {
        // ponytail: the thread wakes every 250 ms to see whether it must stop; a wake pipe if that delay ever matters.
        private const int TickMs = 250;

        // Xlib.h QueuedAlready: count the events already read, without asking the server.
        private const int QueuedAlready = 0;

        private readonly nint display;
        private readonly int selectionNotify;
        private readonly Action onChange;
        private readonly Thread thread;

        // Guards the stamp and the connection: Stamp makes a round trip on it from the reading thread, and it closes under this lock.
        private readonly Lock gate = new();
        private (long Events, nuint Owner, nuint Time) last;
        private bool closed;
        private volatile bool stopping;

        private Watcher(nint display, int selectionNotify, Action onChange)
        {
            this.display = display;
            this.selectionNotify = selectionNotify;
            this.onChange = onChange;
            thread = new Thread(Run) { IsBackground = true, Name = "flick-clipboard" };
            thread.Start();
        }

        // Opens the connection and asks for owner-change events on the caller's thread, so a failure is reported to Start.
        public static Watcher Start(Action onChange)
        {
            nint display;
            try
            {
                display = X11.Open();
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                throw FeatureException.Other("clipboard history needs libX11");
            }

            if (display == 0)
            {
                throw FeatureException.Other("no X11 display was found");
            }

            try
            {
                // The XFixes protocol needs its version asked before any other request.
                var (major, minor) = (5, 0);
                if (XFixesQueryExtension(display, out var eventBase, out _) == 0 || XFixesQueryVersion(display, ref major, ref minor) == 0 || major < 1)
                {
                    throw FeatureException.Other("the XFixes extension is missing");
                }

                var clipboard = XInternAtom(display, "CLIPBOARD", 0);
                XFixesSelectSelectionInput(display, X11.Root(display), clipboard, SetSelectionOwnerNotifyMask);
                return new Watcher(display, eventBase, onChange);
            }
            catch (FeatureException)
            {
                X11.Close(display);
                throw;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                X11.Close(display);
                throw FeatureException.Other("clipboard history needs libXfixes");
            }
        }

        /// <summary>
        /// The events so far (those read off the connection but not yet handled included), and the owner and selection time of the last
        /// one handled. A round trip first, so every owner change the server made before this call is counted. Zero once stopped.
        /// </summary>
        public (long Events, nuint Owner, nuint Time) Stamp()
        {
            lock (gate)
            {
                if (closed)
                {
                    return default;
                }

                X11.Sync(display);
                return (last.Events + XEventsQueued(display, QueuedAlready), last.Owner, last.Time);
            }
        }

        public void Dispose()
        {
            if (stopping)
            {
                return;
            }

            stopping = true;
            thread.Join();
        }

        // The connection is this thread's, but for Stamp's round trip under the lock; closed here when it stops.
        private void Run()
        {
            var message = new byte[X11.EventSize];
            var poll = new Libc.PollFd(X11.ConnectionNumber(display), Libc.PollIn, 0);
            try
            {
                while (!stopping)
                {
                    var changed = false;
                    lock (gate)
                    {
                        while (X11.Pending(display) > 0)
                        {
                            X11.NextEvent(display, message);
                            if (BitConverter.ToInt32(message, 0) == selectionNotify)
                            {
                                last = (last.Events + 1, (nuint)BitConverter.ToUInt64(message, OwnerOffset), (nuint)BitConverter.ToUInt64(message, SelectionTimeOffset));
                                changed = true;
                            }
                        }
                    }

                    if (changed)
                    {
                        onChange();
                    }

                    _ = Libc.Poll(ref poll, 1, TickMs);
                }
            }
            finally
            {
                lock (gate)
                {
                    closed = true;
                    X11.Close(display);
                }
            }
        }
    }
}
