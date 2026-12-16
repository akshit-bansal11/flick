using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Flick.Native;

namespace Flick.Platform;

/// <summary>Reads window properties: the X11 connection in the app, a table in tests.</summary>
internal interface IWindowProperties
{
    /// <summary>The root window.</summary>
    nuint Root { get; }

    /// <summary>The atom named <paramref name="name"/>.</summary>
    nuint Atom(string name);

    /// <summary>The values of a format 32 property (WINDOW, CARDINAL, ATOM); empty when it is missing or the window has gone.</summary>
    nuint[] Values(nuint window, string name);

    /// <summary>The text of a format 8 property (UTF8_STRING as UTF-8, else Latin-1); null when it is missing.</summary>
    string? Text(nuint window, string name);
}

/// <summary>
/// The window switcher's X11 side, through the EWMH properties every common window manager keeps on the root window
/// (PLAN-linux "Platform APIs per feature"): the windows of <c>_NET_CLIENT_LIST_STACKING</c> (else <c>_NET_CLIENT_LIST</c>), topmost
/// first, with their <c>_NET_WM_NAME</c> and <c>_NET_WM_PID</c>; a <c>_NET_ACTIVE_WINDOW</c> request raises one and
/// <c>_NET_CLOSE_WINDOW</c> closes one. The window manager may still decline either. Not used on Wayland, where the compositor does
/// not show other clients' windows to an XWayland client.
/// </summary>
internal sealed partial class X11Windows : IWindowSystem
{
    /// <summary>What a window on every desktop has in <c>_NET_WM_DESKTOP</c>.</summary>
    private const uint AllDesktops = 0xFFFFFFFF;

    /// <summary>
    /// The listable windows of <paramref name="properties"/>, topmost first, as <c>is_listable</c> on Windows: a title, not this process
    /// (<paramref name="ownPid"/>), not marked to skip the taskbar, a normal or dialog window (or no type), on the current desktop or
    /// on all of them. <paramref name="program"/> names the process of a pid.
    /// </summary>
    public static List<WinInfo> Snapshot(IWindowProperties properties, int ownPid, Func<int, string> program)
    {
        var root = properties.Root;
        var stacking = properties.Values(root, "_NET_CLIENT_LIST_STACKING");
        var clients = stacking.Length > 0 ? stacking : properties.Values(root, "_NET_CLIENT_LIST");
        nuint? desktop = properties.Values(root, "_NET_CURRENT_DESKTOP") is [var current, ..] ? current : null;
        var hidden = properties.Atom("_NET_WM_STATE_HIDDEN");
        var skipTaskbar = properties.Atom("_NET_WM_STATE_SKIP_TASKBAR");
        var normal = properties.Atom("_NET_WM_WINDOW_TYPE_NORMAL");
        var dialog = properties.Atom("_NET_WM_WINDOW_TYPE_DIALOG");

        List<WinInfo> windows = [];

        // Both lists run bottom to top (stacking order, or oldest first), so the end is the front.
        for (var i = clients.Length - 1; i >= 0; i--)
        {
            var window = clients[i];
            var title = properties.Text(window, "_NET_WM_NAME") ?? properties.Text(window, "WM_NAME");
            if (string.IsNullOrEmpty(title))
            {
                continue;
            }

            var pid = properties.Values(window, "_NET_WM_PID") is [var p, ..] && p <= (nuint)int.MaxValue ? (int)p : 0;
            if (pid != 0 && pid == ownPid)
            {
                continue;
            }

            var types = properties.Values(window, "_NET_WM_WINDOW_TYPE");
            if (types.Length > 0 && !types.AsSpan().Contains(normal) && !types.AsSpan().Contains(dialog))
            {
                continue;
            }

            var states = properties.Values(window, "_NET_WM_STATE");
            if (states.AsSpan().Contains(skipTaskbar))
            {
                continue;
            }

            if (desktop is { } shown && properties.Values(window, "_NET_WM_DESKTOP") is [var on, ..] && on != shown && on != AllDesktops)
            {
                continue;
            }

            windows.Add(new WinInfo(window, title, pid > 0 ? program(pid) : string.Empty, states.AsSpan().Contains(hidden)));
        }

        return windows;
    }

    /// <summary>The name of process <paramref name="pid"/> (<c>/proc/&lt;pid&gt;/comm</c>), empty when it cannot be read.</summary>
    public static string ProgramOf(int pid)
    {
        try
        {
            return File.ReadAllText("/proc/" + pid.ToString(CultureInfo.InvariantCulture) + "/comm").TrimEnd('\n');
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// The frames Snip's window area offers, front first, in root-window pixels: each listable window (as <see cref="Snapshot"/>) that is
    /// not minimised, widened by its <c>_NET_FRAME_EXTENTS</c> (left, right, top, bottom) so the decorations are in the shot.
    /// <paramref name="geometry"/> reads a window's client area.
    /// </summary>
    public static List<SnipPixelRect> Frames(IWindowProperties properties, Func<nuint, (int X, int Y, int W, int H)?> geometry, int ownPid)
    {
        List<SnipPixelRect> frames = [];
        foreach (var window in Snapshot(properties, ownPid, _ => string.Empty))
        {
            if (window.Minimised || geometry((nuint)window.Handle) is not { } g)
            {
                continue;
            }

            var (left, right, top, bottom) = properties.Values((nuint)window.Handle, "_NET_FRAME_EXTENTS") is [var l, var r, var t, var b, ..]
                ? (Extent(l), Extent(r), Extent(t), Extent(b))
                : (0, 0, 0, 0);
            frames.Add(new SnipPixelRect(g.X - left, g.Y - top, g.W + left + right, g.H + top + bottom));
        }

        return frames;
    }

    /// <summary>The window frames of the running X11 session, read as above; empty when there is no display.</summary>
    public static List<SnipPixelRect> Frames()
    {
        try
        {
            return WithDisplay(display => Frames(new X11Properties(display), window => X11.Geometry(display, window), Environment.ProcessId));
        }
        catch (FeatureException e)
        {
            Log.Write("No window list for Snip: " + e.Message);
            return [];
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<WinInfo> List() => WithDisplay(display => Snapshot(new X11Properties(display), Environment.ProcessId, ProgramOf));

    // A frame extent, kept sane: a window manager that writes nonsense adds nothing.
    private static int Extent(nuint value) => value <= 512 ? (int)value : 0;

    /// <inheritdoc />
    public void Focus(ulong handle) => Request(handle, X11.Activate, "The window manager would not bring that window to the front.");

    /// <inheritdoc />
    public void Close(ulong handle) => Request(handle, X11.CloseWindow, "The window action failed: the close request could not be sent.");

    // Sends a request about a window. A stale id is an error, as on Windows: the window must still be one the window manager manages.
    private static void Request(ulong handle, Func<nint, nuint, bool> send, string refused) => _ = WithDisplay(display =>
    {
        var properties = new X11Properties(display);
        if (!properties.Values(properties.Root, "_NET_CLIENT_LIST").AsSpan().Contains((nuint)handle))
        {
            throw FeatureException.Other("That window is gone.");
        }

        if (!send(display, (nuint)handle))
        {
            throw FeatureException.Other(refused);
        }

        return true;
    });

    private static T WithDisplay<T>(Func<nint, T> body)
    {
        nint display;
        try
        {
            display = X11.Open();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            throw FeatureException.Other("The window list needs libX11.");
        }

        if (display == 0)
        {
            throw FeatureException.Other("No X11 display was found.");
        }

        try
        {
            return body(display);
        }
        finally
        {
            X11.Close(display);
        }
    }

    /// <summary>The properties of one open display connection; atoms are interned once each.</summary>
    internal sealed partial class X11Properties(nint display) : IWindowProperties
    {
        private const string Xlib = "libX11.so.6";

        // AnyPropertyType; a title above 64 KB is not read in full.
        private const nuint AnyPropertyType = 0;
        private const nint MaxUnits = 16 * 1024;

        private readonly Dictionary<string, nuint> atoms = new(StringComparer.Ordinal);

        public nuint Root => X11.Root(display);

        public nuint Atom(string name)
        {
            if (!atoms.TryGetValue(name, out var atom))
            {
                atom = XInternAtom(display, name, 0);
                atoms[name] = atom;
            }

            return atom;
        }

        public nuint[] Values(nuint window, string name)
        {
            var (_, format, bytes) = Read(window, name);
            return format == 32 ? MemoryMarshal.Cast<byte, nuint>(bytes).ToArray() : [];
        }

        public string? Text(nuint window, string name)
        {
            var (type, format, bytes) = Read(window, name);
            if (format != 8)
            {
                return null;
            }

            return type == Atom("UTF8_STRING") ? Encoding.UTF8.GetString(bytes) : Encoding.Latin1.GetString(bytes);
        }

        // The property's type, format and bytes; format 0 when it is missing. Invariant: on success Xlib hands over `items` elements at
        // `data` (format 32 elements are C longs, eight bytes each on LP64), copied out here and freed once with XFree.
        private (nuint Type, int Format, byte[] Bytes) Read(nuint window, string name)
        {
            if (XGetWindowProperty(display, window, Atom(name), 0, MaxUnits, 0, AnyPropertyType, out var type, out var format, out var items, out _, out var data) != 0)
            {
                return (0, 0, []);
            }

            try
            {
                if (data == 0)
                {
                    return (0, 0, []);
                }

                var size = format switch
                {
                    8 => 1,
                    16 => 2,
                    32 => IntPtr.Size,
                    _ => 0,
                };
                var bytes = new byte[(int)items * size];
                Marshal.Copy(data, bytes, 0, bytes.Length);
                return (type, format, bytes);
            }
            finally
            {
                if (data != 0)
                {
                    _ = XFree(data);
                }
            }
        }

        [LibraryImport(Xlib, StringMarshalling = StringMarshalling.Utf8)]
        private static partial nuint XInternAtom(nint display, string name, int onlyIfExists);

        [LibraryImport(Xlib)]
        private static partial int XGetWindowProperty(
            nint display,
            nuint window,
            nuint property,
            nint offset,
            nint length,
            int delete,
            nuint type,
            out nuint actualType,
            out int actualFormat,
            out nuint items,
            out nuint bytesAfter,
            out nint data);

        [LibraryImport(Xlib)]
        private static partial int XFree(nint data);
    }
}
