using System.Globalization;

namespace Flick;

/// <summary>
/// A frozen capture of one monitor (<c>Shot</c> of the Windows shell): RGBA bytes, 4 a pixel, row by row, in physical pixels, with
/// <see cref="Scale"/> physical pixels per logical one. Held in memory only, and dropped when the snip ends; never written to disk.
/// </summary>
/// <param name="Rgba">The pixels.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Scale">Physical pixels per logical pixel (1, or 2 at 200%).</param>
internal sealed record SnipShot(ReadOnlyMemory<byte> Rgba, int Width, int Height, double Scale)
{
    /// <summary>Where the captured area starts on the desktop, in physical pixels; the overlay is placed there.</summary>
    public (int X, int Y) Origin { get; init; }

    /// <summary>Side of a sample for <see cref="SnipPixels.IsMostlyBlack"/>, in pixels.</summary>
    public const int SampleSide = 100;

    /// <summary>The monitor's size in logical pixels: what the overlay covers.</summary>
    public SnipSize Logical => new(Width / Scale, Height / Scale);

    /// <summary>The colour at physical pixel (<paramref name="x"/>, <paramref name="y"/>); null off the image.</summary>
    public SnipColour? Pixel(int x, int y) =>
        x >= 0 && y >= 0 && x < Width && y < Height ? SnipPixels.At(Rgba.Span, (y * Width) + x) : null;

    /// <summary>The colour under the logical point <paramref name="point"/>; null off the image.</summary>
    public SnipColour? ColourAt(SnipPoint point) => SnipGeometry.PixelAt(point, Scale) is { } at ? Pixel(at.X, at.Y) : null;

    /// <summary>
    /// The 9 by 9 pixels around the logical point <paramref name="point"/>, row by row (<c>snip_loupe</c>); null cells are off the image.
    /// </summary>
    public SnipColour?[] Loupe(SnipPoint point)
    {
        const int Half = SnipLook.LoupeCells / 2;
        var cells = new SnipColour?[SnipLook.LoupeCells * SnipLook.LoupeCells];
        if (SnipGeometry.PixelAt(point, Scale) is not { } centre)
        {
            return cells;
        }

        for (var dy = -Half; dy <= Half; dy++)
        {
            for (var dx = -Half; dx <= Half; dx++)
            {
                cells[((dy + Half) * SnipLook.LoupeCells) + dx + Half] = Pixel(centre.X + dx, centre.Y + dy);
            }
        }

        return cells;
    }

    /// <summary>The pixels of <paramref name="rect"/> (already clamped by <see cref="SnipGeometry.SelectionToPixels"/>), as RGBA.</summary>
    public byte[] Crop(SnipPixelRect rect)
    {
        var output = new byte[rect.W * rect.H * 4];
        var source = Rgba.Span;
        for (var row = 0; row < rect.H; row++)
        {
            source.Slice((((rect.Y + row) * Width) + rect.X) * 4, rect.W * 4).CopyTo(output.AsSpan(row * rect.W * 4));
        }

        return output;
    }

    /// <summary>At most <see cref="SampleSide"/> by <see cref="SampleSide"/> pixels spread evenly over <paramref name="rect"/>, as RGBA: what the protected-video check reads.</summary>
    public byte[] Sample(SnipPixelRect rect)
    {
        var (w, h) = (Math.Min(rect.W, SampleSide), Math.Min(rect.H, SampleSide));
        var output = new byte[w * h * 4];
        var source = Rgba.Span;
        for (var row = 0; row < h; row++)
        {
            var y = rect.Y + (int)((long)row * rect.H / h);
            for (var column = 0; column < w; column++)
            {
                var x = rect.X + (int)((long)column * rect.W / w);
                source.Slice(((y * Width) + x) * 4, 4).CopyTo(output.AsSpan(((row * w) + column) * 4));
            }
        }

        return output;
    }
}

/// <summary>A capture that did not happen, with the card's message.</summary>
internal sealed class SnipCaptureException(SnipError error) : Exception(error.Message)
{
    /// <summary>What the card shows.</summary>
    public SnipError Error { get; } = error;
}

/// <summary>Captures the monitor under the pointer. The seam between the snip flow and X11 or the Wayland portal; tests pass a fake.</summary>
internal interface ISnipCapture
{
    /// <summary>The capture, off the UI thread. Throws <see cref="SnipCaptureException"/> when there is none.</summary>
    Task<SnipShot> Capture(CancellationToken cancellationToken);
}

/// <summary>HiDPI scale of an X11 or XWayland session, as GTK reads it.</summary>
internal static class SnipScale
{
    /// <summary>
    /// Physical pixels per logical pixel: <c>GDK_SCALE</c> when it is a whole number of at least 1, else <c>Xft.dpi</c> from the X resource
    /// string <paramref name="resources"/> divided by 96, else 1.
    /// </summary>
    public static double From(string? resources, string? gdkScale)
    {
        if (int.TryParse(gdkScale, NumberStyles.None, CultureInfo.InvariantCulture, out var whole) && whole >= 1)
        {
            return whole;
        }

        foreach (var line in (resources ?? string.Empty).Split('\n'))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0
                && line[..colon].Trim() == "Xft.dpi"
                && double.TryParse(line[(colon + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var dpi)
                && dpi >= 24
                && dpi <= 960)
            {
                return dpi / 96;
            }
        }

        return 1;
    }
}
