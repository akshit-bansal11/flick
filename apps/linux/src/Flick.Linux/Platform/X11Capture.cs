using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Flick.Native;

namespace Flick.Platform;

/// <summary>
/// Snip capture on X11: the monitor under the pointer (XRandR monitors; the whole root window when libXrandr is missing), read with
/// <c>XGetImage</c> into memory. Nothing is written to disk. Not for Wayland: there the XWayland root shows no native window, so the
/// portal (<see cref="PortalScreenshot"/>) captures instead.
/// </summary>
internal sealed partial class X11Capture : ISnipCapture
{
    private const string Xlib = "libX11.so.6";
    private const string Xrandr = "libXrandr.so.2";

    // X.h: ZPixmap, MSBFirst. AllPlanes is every bit set.
    private const int ZPixmap = 2;
    private const int MsbFirst = 1;
    private static readonly nuint AllPlanes = nuint.MaxValue;

    // XImage on LP64: width 0, height 4, data 16, byte_order 24, bytes_per_line 44, bits_per_pixel 48, the three masks 56, 64, 72,
    // and the function table from 88, whose second entry (96) is destroy_image.
    private const int ImageData = 16;
    private const int ImageByteOrder = 24;
    private const int ImageBytesPerLine = 44;
    private const int ImageBitsPerPixel = 48;
    private const int ImageRedMask = 56;
    private const int ImageGreenMask = 64;
    private const int ImageBlueMask = 72;
    private const int ImageDestroy = 96;

    // XRRMonitorInfo on LP64: name 0, primary 8, automatic 12, noutput 16, x 20, y 24, width 28, height 32, mwidth 36, mheight 40,
    // outputs 48; 56 bytes.
    private const int MonitorSize = 56;
    private const int MonitorX = 20;

    /// <inheritdoc />
    public Task<SnipShot> Capture(CancellationToken cancellationToken) => Task.Run(Grab, cancellationToken);

    /// <summary>The monitor of <paramref name="monitors"/> that holds (<paramref name="x"/>, <paramref name="y"/>), else the first, else null.</summary>
    internal static (int X, int Y, int W, int H)? Under(List<(int X, int Y, int W, int H)> monitors, int x, int y)
    {
        for (var i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            if (x >= m.X && y >= m.Y && x < m.X + m.W && y < m.Y + m.H)
            {
                return m;
            }
        }

        return monitors.Count > 0 ? monitors[0] : null;
    }

    /// <summary>
    /// A 32-bit-per-pixel ZPixmap's bytes as RGBA, channels found through the visual's masks. Throws <see cref="SnipCaptureException"/>
    /// for any other depth (a 16-bit or 8-bit display).
    /// </summary>
    internal static byte[] ToRgba(ReadOnlySpan<byte> data, int width, int height, int bytesPerLine, int bitsPerPixel, bool msbFirst, ulong red, ulong green, ulong blue)
    {
        if (bitsPerPixel != 32 || bytesPerLine < width * 4 || data.Length < (long)bytesPerLine * height)
        {
            throw new SnipCaptureException(SnipError.Capture("this display's pixel format is not supported"));
        }

        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var line = data.Slice(y * bytesPerLine, width * 4);
            for (var x = 0; x < width; x++)
            {
                var word = line.Slice(x * 4, 4);
                ulong pixel = msbFirst ? BinaryPrimitives.ReadUInt32BigEndian(word) : BinaryPrimitives.ReadUInt32LittleEndian(word);
                var at = ((y * width) + x) * 4;
                rgba[at] = Channel(pixel, red);
                rgba[at + 1] = Channel(pixel, green);
                rgba[at + 2] = Channel(pixel, blue);
                rgba[at + 3] = 255;
            }
        }

        return rgba;
    }

    // The bits of `mask` in `pixel`, scaled to 0..255.
    private static byte Channel(ulong pixel, ulong mask)
    {
        if (mask == 0)
        {
            return 0;
        }

        var shift = BitOperations.TrailingZeroCount(mask);
        var max = mask >> shift;
        return (byte)(((pixel & mask) >> shift) * 255 / max);
    }

    private static SnipShot Grab()
    {
        var display = X11.Open();
        if (display == 0)
        {
            throw new SnipCaptureException(SnipError.Capture("no X11 display"));
        }

        try
        {
            var root = X11.Root(display);
            var screen = XDefaultScreen(display);
            var full = (0, 0, XDisplayWidth(display, screen), XDisplayHeight(display, screen));
            _ = XQueryPointer(display, root, out _, out _, out var pointerX, out var pointerY, out _, out _, out _);
            var (x, y, w, h) = Under(Monitors(display, root), pointerX, pointerY) ?? full;
            var scale = SnipScale.From(Marshal.PtrToStringUTF8(XResourceManagerString(display)), Environment.GetEnvironmentVariable("GDK_SCALE"));
            return new SnipShot(Read(display, root, x, y, w, h), w, h, scale) { Origin = (x, y) };
        }
        finally
        {
            X11.Close(display);
        }
    }

    // The active monitors, or none when libXrandr is missing or has no monitors to report.
    private static List<(int X, int Y, int W, int H)> Monitors(nint display, nuint root)
    {
        var found = new List<(int X, int Y, int W, int H)>();
        try
        {
            var list = XRRGetMonitors(display, root, 1, out var count);
            if (list == 0)
            {
                return found;
            }

            for (var i = 0; i < count; i++)
            {
                var at = (i * MonitorSize) + MonitorX;
                found.Add((Marshal.ReadInt32(list, at), Marshal.ReadInt32(list, at + 4), Marshal.ReadInt32(list, at + 8), Marshal.ReadInt32(list, at + 12)));
            }

            XRRFreeMonitors(list);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // No XRandR 1.5: the whole root window is captured.
        }

        return found;
    }

    private static unsafe byte[] Read(nint display, nuint root, int x, int y, int w, int h)
    {
        var image = XGetImage(display, root, x, y, (uint)w, (uint)h, AllPlanes, ZPixmap);
        if (image == 0)
        {
            throw new SnipCaptureException(SnipError.Capture("the X server returned no image"));
        }

        try
        {
            var bytesPerLine = Marshal.ReadInt32(image, ImageBytesPerLine);
            var data = new byte[(long)bytesPerLine * h];
            Marshal.Copy(Marshal.ReadIntPtr(image, ImageData), data, 0, data.Length);
            return ToRgba(
                data,
                w,
                h,
                bytesPerLine,
                Marshal.ReadInt32(image, ImageBitsPerPixel),
                Marshal.ReadInt32(image, ImageByteOrder) == MsbFirst,
                (ulong)Marshal.ReadInt64(image, ImageRedMask),
                (ulong)Marshal.ReadInt64(image, ImageGreenMask),
                (ulong)Marshal.ReadInt64(image, ImageBlueMask));
        }
        finally
        {
            // XDestroyImage is a macro over the image's own function table.
            var destroy = (delegate* unmanaged<nint, int>)Marshal.ReadIntPtr(image, ImageDestroy);
            _ = destroy(image);
        }
    }

    [LibraryImport(Xlib)]
    private static partial int XDefaultScreen(nint display);

    [LibraryImport(Xlib)]
    private static partial int XDisplayWidth(nint display, int screen);

    [LibraryImport(Xlib)]
    private static partial int XDisplayHeight(nint display, int screen);

    [LibraryImport(Xlib)]
    private static partial int XQueryPointer(
        nint display,
        nuint window,
        out nuint root,
        out nuint child,
        out int rootX,
        out int rootY,
        out int windowX,
        out int windowY,
        out uint mask);

    [LibraryImport(Xlib)]
    private static partial nint XGetImage(nint display, nuint drawable, int x, int y, uint width, uint height, nuint planeMask, int format);

    [LibraryImport(Xlib)]
    private static partial nint XResourceManagerString(nint display);

    [LibraryImport(Xrandr)]
    private static partial nint XRRGetMonitors(nint display, nuint window, int getActive, out int count);

    [LibraryImport(Xrandr)]
    private static partial void XRRFreeMonitors(nint monitors);
}
