using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Flick.Native;

namespace Flick.Platform;

/// <summary>
/// Reads the X11 PRIMARY selection, the text the user has selected, without a keystroke: <c>XConvertSelection</c> to UTF8_STRING on a
/// private 1x1 window, then the property the owner wrote. Blocks for at most <see cref="Wait"/>; call it off the UI thread. Clipboard
/// history asks the CLIPBOARD selection through the same <see cref="Convert"/>.
/// </summary>
internal static partial class PrimarySelection
{
    /// <summary>The longest wait for the selection's owner to answer.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(500);

    private const string Xlib = "libX11.so.6";

    // X.h: the predefined PRIMARY atom, SelectionNotify, AnyPropertyType and CurrentTime.
    private const nuint XaPrimary = 1;
    private const int SelectionNotify = 31;
    private const nuint AnyPropertyType = 0;
    private const nuint CurrentTime = 0;

    // XSelectionEvent on LP64: requestor 32, selection 40, target 48, property 56.
    private const int RequestorOffset = 32;
    private const int PropertyOffset = 56;

    // A selection above 4 MB (in 32-bit units) is not read; an owner sends one that big with INCR, which is not handled either.
    private const nint MaxUnits = 1 << 20;

    /// <summary>The selected text; null when nothing is selected, the owner did not answer in time, or there is no X11 display.</summary>
    public static string? Read() => ReadSelection(null);

    /// <summary>The CLIPBOARD selection's text, read the same way: null when it holds none, the owner did not answer, or there is no X11 display.</summary>
    public static string? Clipboard() => ReadSelection("CLIPBOARD");

    // PRIMARY when the name is null, else the named selection.
    private static string? ReadSelection(string? name)
    {
        try
        {
            return ReadCore(name);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static string? ReadCore(string? name)
    {
        var display = X11.Open();
        if (display == 0)
        {
            return null;
        }

        try
        {
            return Utf8(display, name is null ? XaPrimary : XInternAtom(display, name, 0));
        }
        finally
        {
            X11.Close(display);
        }
    }

    /// <summary>The text of <paramref name="selection"/> on <paramref name="display"/>, asked for as UTF8_STRING; null when there is none.</summary>
    internal static string? Utf8(nint display, nuint selection) =>
        Convert(display, selection, XInternAtom(display, "UTF8_STRING", 0)) is { Format: 8, Bytes.Length: > 0 } answer ? Encoding.UTF8.GetString(answer.Bytes) : null;

    /// <summary>
    /// Asks the owner of <paramref name="selection"/> for <paramref name="target"/> on a private 1x1 window, waiting at most
    /// <see cref="Wait"/>: the answer's format and bytes, or null when the owner did not answer in time, refused, or there is no owner.
    /// </summary>
    internal static (int Format, byte[] Bytes)? Convert(nint display, nuint selection, nuint target)
    {
        nuint window = 0;
        try
        {
            window = XCreateSimpleWindow(display, X11.Root(display), 0, 0, 1, 1, 0, 0, 0);
            var property = XInternAtom(display, "FLICK_SELECTION", 0);
            _ = XConvertSelection(display, selection, target, property, window, CurrentTime);
            _ = XFlush(display);
            return Answered(display, window) ? Property(display, window, property) : null;
        }
        finally
        {
            if (window != 0)
            {
                _ = XDestroyWindow(display, window);
            }
        }
    }

    /// <summary>Waits for the SelectionNotify to <paramref name="window"/>; false on a timeout or when the owner refused (property None).</summary>
    private static bool Answered(nint display, nuint window)
    {
        var started = Stopwatch.GetTimestamp();
        var message = new byte[X11.EventSize];
        var poll = new Libc.PollFd(X11.ConnectionNumber(display), Libc.PollIn, 0);
        while (true)
        {
            while (X11.Pending(display) > 0)
            {
                X11.NextEvent(display, message);
                if (BitConverter.ToInt32(message, 0) == SelectionNotify && BitConverter.ToUInt64(message, RequestorOffset) == window)
                {
                    return BitConverter.ToUInt64(message, PropertyOffset) != 0;
                }
            }

            var left = Wait - Stopwatch.GetElapsedTime(started);
            if (left <= TimeSpan.Zero)
            {
                return false;
            }

            _ = Libc.Poll(ref poll, 1, (int)Math.Ceiling(left.TotalMilliseconds));
        }
    }

    /// <summary>
    /// The format and bytes the owner put in <paramref name="property"/> (deleted as it is read). Invariant: on success Xlib hands over
    /// <c>items</c> elements at <c>data</c> (format 32 elements are C longs, eight bytes each on LP64), copied out here and freed once.
    /// </summary>
    private static (int Format, byte[] Bytes)? Property(nint display, nuint window, nuint property)
    {
        if (XGetWindowProperty(display, window, property, 0, MaxUnits, 1, AnyPropertyType, out _, out var format, out var items, out _, out var data) != 0)
        {
            return null;
        }

        try
        {
            var size = format switch
            {
                8 => 1,
                16 => 2,
                32 => IntPtr.Size,
                _ => 0,
            };
            if (data == 0 || size == 0)
            {
                return null;
            }

            var bytes = new byte[(int)items * size];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            return (format, bytes);
        }
        finally
        {
            if (data != 0)
            {
                _ = XFree(data);
            }
        }
    }

    [LibraryImport(Xlib)]
    private static partial nuint XCreateSimpleWindow(nint display, nuint parent, int x, int y, uint width, uint height, uint borderWidth, nuint border, nuint background);

    [LibraryImport(Xlib)]
    private static partial int XDestroyWindow(nint display, nuint window);

    [LibraryImport(Xlib, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nuint XInternAtom(nint display, string name, int onlyIfExists);

    [LibraryImport(Xlib)]
    private static partial int XConvertSelection(nint display, nuint selection, nuint target, nuint property, nuint requestor, nuint time);

    [LibraryImport(Xlib)]
    private static partial int XFlush(nint display);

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
