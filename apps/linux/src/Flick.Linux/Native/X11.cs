using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Flick.Native;

/// <summary>
/// Xlib, as far as the bar needs it: which window was active before the bar showed, asking the window manager to activate a
/// window, and a passive key grab. libX11 by its versioned name, as libc is. Every call is on a display connection the caller
/// opened with <see cref="Open"/>; nothing here is shared between threads.
/// </summary>
internal static partial class X11
{
    /// <summary>Event type of a key press (X.h <c>KeyPress</c>).</summary>
    public const int KeyPress = 2;

    /// <summary>XKeyEvent's <c>state</c> offset on LP64 (type 0, serial 8, send_event 16, display 24, window 32, root 40, subwindow 48, time 56, x 64, y 68, x_root 72, y_root 76).</summary>
    public const int StateOffset = 80;

    /// <summary>XKeyEvent's <c>keycode</c> offset on LP64.</summary>
    public const int KeycodeOffset = 84;

    /// <summary>The size of an XEvent: a union padded to long[24].</summary>
    public const int EventSize = 192;

    private const string Xlib = "libX11.so.6";

    // From X11/X.h: ClientMessage, SubstructureNotifyMask | SubstructureRedirectMask, KeyPressMask, GrabModeAsync.
    private const int ClientMessageType = 33;
    private const nint RootMask = 0x180000;
    private const nint KeyPressMask = 1;
    private const int GrabModeAsync = 1;

    // XClientMessageEvent on LP64: window 32, message_type 40, format 48, data 56 (long[5] for format 32).
    private const int WindowOffset = 32;
    private const int MessageTypeOffset = 40;
    private const int FormatOffset = 48;
    private const int DataOffset = 56;

    // EWMH: a pager (source 2) is honoured by window managers more readily than an application (source 1).
    private const long PagerSource = 2;

    // XGetWindowProperty counts its length in 32-bit units whatever the format.
    private const int MaxUnits = 1024;

    // XErrorEvent on LP64: error_code at 32, request_code at 33. X.h BadAccess, Xproto.h X_GrabKey.
    private const int ErrorCodeOffset = 32;
    private const int RequestCodeOffset = 33;
    private const byte BadAccess = 10;
    private const byte GrabKeyRequest = 33;

    // struct _XDisplay on LP64: ext_data 0, free_funcs 8, fd 16, conn_checker 20, proto versions 24 and 28, vendor 32, resource_base 40, resource_mask 48.
    private const int ResourceMaskOffset = 48;

    private static readonly Lazy<bool> Prepared = new(Prepare);

    // The connections whose last XGrabKey was refused with BadAccess: the error handler adds, GrabKey takes the entry out.
    private static readonly ConcurrentDictionary<nint, bool> RefusedGrabs = new();

    /// <summary>
    /// A display connection on <c>$DISPLAY</c> that stays open until <see cref="Close"/>, or 0 when none can be opened. Xlib's default
    /// answer to an X error (a window that went away) is to end the process, so the first call installs a handler that ignores it.
    /// </summary>
    public static nint Open()
    {
        _ = Prepared.Value;
        return XOpenDisplay(0);
    }

    /// <summary>Closes a connection from <see cref="Open"/>. XCloseDisplay sends what is queued first.</summary>
    public static void Close(nint display) => _ = XCloseDisplay(display);

    /// <summary>
    /// The server's resource id mask for <paramref name="display"/>: the bits a client numbers its own windows in, the same for every
    /// client of one server. Read from the Display struct (<c>resource_mask</c>, offset 48 on LP64, the layout Xlib has kept since R6).
    /// </summary>
    public static nuint ResourceMask(nint display) => (nuint)Marshal.ReadIntPtr(display, ResourceMaskOffset);

    /// <summary>Where the pointer is on the root window (<c>XQueryPointer</c>), or null when it is on another screen of the display.</summary>
    public static (int X, int Y)? Pointer(nint display) =>
        XQueryPointer(display, XDefaultRootWindow(display), out _, out _, out var x, out var y, out _, out _, out _) != 0 ? (x, y) : null;

    /// <summary>The root window of <paramref name="display"/>.</summary>
    public static nuint Root(nint display) => XDefaultRootWindow(display);

    /// <summary>
    /// Where <paramref name="window"/> is on the root window and how big it is, without decorations (<c>XGetGeometry</c> and
    /// <c>XTranslateCoordinates</c>); null when the window has gone.
    /// </summary>
    public static (int X, int Y, int W, int H)? Geometry(nint display, nuint window)
    {
        if (XGetGeometry(display, window, out _, out _, out _, out var width, out var height, out _, out _) == 0
            || XTranslateCoordinates(display, window, XDefaultRootWindow(display), 0, 0, out var x, out var y, out _) == 0)
        {
            return null;
        }

        return (x, y, (int)Math.Min(width, int.MaxValue), (int)Math.Min(height, int.MaxValue));
    }

    /// <summary>The window the window manager calls active (<c>_NET_ACTIVE_WINDOW</c>), 0 when there is none.</summary>
    public static nuint ActiveWindow(nint display)
    {
        var atom = XInternAtom(display, "_NET_ACTIVE_WINDOW", 0);
        return Longs(display, XDefaultRootWindow(display), atom) is [var window, ..] ? window : 0;
    }

    /// <summary>
    /// Asks the window manager to activate <paramref name="window"/> (<c>_NET_ACTIVE_WINDOW</c>, source a pager, no timestamp). A
    /// post: the window manager may still decline. False when nothing could be sent.
    /// </summary>
    public static bool Activate(nint display, nuint window)
    {
        var root = XDefaultRootWindow(display);
        var message = ActivateMessage(window, XInternAtom(display, "_NET_ACTIVE_WINDOW", 0));
        var sent = XSendEvent(display, root, 0, RootMask, message) != 0;
        _ = XFlush(display);
        return sent;
    }

    /// <summary>
    /// Asks the window manager to close <paramref name="window"/> (<c>_NET_CLOSE_WINDOW</c>, source a pager, no timestamp); the
    /// application may still ask the user first. False when nothing could be sent.
    /// </summary>
    public static bool CloseWindow(nint display, nuint window)
    {
        var root = XDefaultRootWindow(display);
        var message = CloseMessage(window, XInternAtom(display, "_NET_CLOSE_WINDOW", 0));
        var sent = XSendEvent(display, root, 0, RootMask, message) != 0;
        _ = XFlush(display);
        return sent;
    }

    /// <summary>A format 32 XClientMessageEvent asking for <paramref name="window"/> to be active, as Xlib lays it out. The fields left 0 are ones XSendEvent fills in or ignores.</summary>
    internal static byte[] ActivateMessage(nuint window, nuint messageType) => ClientMessage(window, messageType, PagerSource, 0);

    /// <summary>A format 32 XClientMessageEvent asking for <paramref name="window"/> to close: data[0] the timestamp (0), data[1] the source.</summary>
    internal static byte[] CloseMessage(nuint window, nuint messageType) => ClientMessage(window, messageType, 0, PagerSource);

    private static byte[] ClientMessage(nuint window, nuint messageType, long first, long second)
    {
        var message = new byte[EventSize];
        BinaryPrimitives.WriteInt32LittleEndian(message, ClientMessageType);
        BinaryPrimitives.WriteUInt64LittleEndian(message.AsSpan(WindowOffset), window);
        BinaryPrimitives.WriteUInt64LittleEndian(message.AsSpan(MessageTypeOffset), messageType);
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(FormatOffset), 32);
        BinaryPrimitives.WriteInt64LittleEndian(message.AsSpan(DataOffset), first);
        BinaryPrimitives.WriteInt64LittleEndian(message.AsSpan(DataOffset + 8), second);
        return message;
    }

    /// <summary>The keycode for the keysym named <paramref name="keysymName"/> on this display, 0 when the name or the key does not exist.</summary>
    public static byte Keycode(nint display, string keysymName)
    {
        var keysym = XStringToKeysym(keysymName);
        return keysym == 0 ? (byte)0 : XKeysymToKeycode(display, keysym);
    }

    /// <summary>
    /// Grabs <paramref name="keycode"/> with <paramref name="modifiers"/> on the root window, and selects key presses there so the
    /// events arrive on this connection. The caller grabs each Num Lock and Caps Lock variant it wants. False when the server refused
    /// the grab because another client holds the key (BadAccess); the round trip makes the answer known before this returns.
    /// </summary>
    public static bool GrabKey(nint display, byte keycode, uint modifiers)
    {
        var root = XDefaultRootWindow(display);
        _ = RefusedGrabs.TryRemove(display, out _);
        _ = XSelectInput(display, root, KeyPressMask);
        _ = XGrabKey(display, keycode, modifiers, root, 0, GrabModeAsync, GrabModeAsync);
        _ = XSync(display, 0);
        return !RefusedGrabs.TryRemove(display, out _);
    }

    /// <summary>Releases a grab from <see cref="GrabKey"/>. Queued only: <see cref="Sync"/> makes the server handle it.</summary>
    public static void UngrabKey(nint display, byte keycode, uint modifiers) =>
        _ = XUngrabKey(display, keycode, modifiers, XDefaultRootWindow(display));

    /// <summary>Sends what is queued and waits until the server has handled it.</summary>
    public static void Sync(nint display) => _ = XSync(display, 0);

    /// <summary>The number of events waiting on <paramref name="display"/>.</summary>
    public static int Pending(nint display) => XPending(display);

    /// <summary>Takes the next event into <paramref name="message"/> (<see cref="EventSize"/> bytes).</summary>
    public static void NextEvent(nint display, byte[] message) => _ = XNextEvent(display, message);

    /// <summary>The descriptor of the connection, for <c>poll</c>.</summary>
    public static int ConnectionNumber(nint display) => XConnectionNumber(display);

    /// <summary>A format 32 property. Xlib hands those over as an array of long, so eight bytes each here.</summary>
    private static ReadOnlySpan<nuint> Longs(nint display, nuint window, nuint property) =>
        MemoryMarshal.Cast<byte, nuint>(Property(display, window, property));

    /// <summary>The property's bytes, or none when it is missing, not format 32, or the window has gone.</summary>
    private static byte[] Property(nint display, nuint window, nuint property)
    {
        // Type 0 is AnyPropertyType.
        if (XGetWindowProperty(display, window, property, 0, MaxUnits, 0, 0, out _, out var actual, out var items, out _, out var data) != 0)
        {
            return [];
        }

        try
        {
            if (data == 0 || actual != 32)
            {
                return [];
            }

            var bytes = new byte[(int)items * IntPtr.Size];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            if (data != 0)
            {
                _ = XFree(data);
            }
        }
    }

    private static unsafe bool Prepare()
    {
        _ = XInitThreads();
        _ = XSetErrorHandler(&IgnoreError);
        return true;
    }

    // Every X error is ignored (Xlib's default ends the process); a refused key grab is noted for GrabKey to report.
    [UnmanagedCallersOnly]
    private static int IgnoreError(nint display, nint error)
    {
        if (Marshal.ReadByte(error, ErrorCodeOffset) == BadAccess && Marshal.ReadByte(error, RequestCodeOffset) == GrabKeyRequest)
        {
            RefusedGrabs[display] = true;
        }

        return 0;
    }

    [LibraryImport(Xlib)]
    private static partial int XQueryPointer(nint display, nuint window, out nuint root, out nuint child, out int rootX, out int rootY, out int windowX, out int windowY, out uint mask);

    [LibraryImport(Xlib)]
    private static partial int XGetGeometry(nint display, nuint drawable, out nuint root, out int x, out int y, out uint width, out uint height, out uint border, out uint depth);

    [LibraryImport(Xlib)]
    private static partial int XTranslateCoordinates(nint display, nuint source, nuint destination, int sourceX, int sourceY, out int x, out int y, out nuint child);

    [LibraryImport(Xlib)]
    private static partial int XInitThreads();

    [LibraryImport(Xlib)]
    private static unsafe partial nint XSetErrorHandler(delegate* unmanaged<nint, nint, int> handler);

    [LibraryImport(Xlib)]
    private static partial nint XOpenDisplay(nint name);

    [LibraryImport(Xlib)]
    private static partial int XCloseDisplay(nint display);

    [LibraryImport(Xlib)]
    private static partial nuint XDefaultRootWindow(nint display);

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
    private static partial int XSendEvent(nint display, nuint window, int propagate, nint mask, byte[] message);

    [LibraryImport(Xlib)]
    private static partial int XFlush(nint display);

    [LibraryImport(Xlib)]
    private static partial int XSync(nint display, int discard);

    [LibraryImport(Xlib)]
    private static partial int XFree(nint data);

    [LibraryImport(Xlib, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nuint XStringToKeysym(string name);

    [LibraryImport(Xlib)]
    private static partial byte XKeysymToKeycode(nint display, nuint keysym);

    [LibraryImport(Xlib)]
    private static partial int XSelectInput(nint display, nuint window, nint mask);

    [LibraryImport(Xlib)]
    private static partial int XGrabKey(nint display, int keycode, uint modifiers, nuint grabWindow, int ownerEvents, int pointerMode, int keyboardMode);

    [LibraryImport(Xlib)]
    private static partial int XUngrabKey(nint display, int keycode, uint modifiers, nuint grabWindow);

    [LibraryImport(Xlib)]
    private static partial int XPending(nint display);

    [LibraryImport(Xlib)]
    private static partial int XNextEvent(nint display, [Out] byte[] message);

    [LibraryImport(Xlib)]
    private static partial int XConnectionNumber(nint display);
}
