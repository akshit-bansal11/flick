namespace Flick;

/// <summary>A point in overlay pixels (logical, device-independent), from the captured monitor's top-left.</summary>
/// <param name="X">Left offset.</param>
/// <param name="Y">Top offset.</param>
internal readonly record struct SnipPoint(double X, double Y);

/// <summary>A size in overlay pixels.</summary>
/// <param name="W">Width.</param>
/// <param name="H">Height.</param>
internal readonly record struct SnipSize(double W, double H);

/// <summary>A rectangle in overlay pixels.</summary>
/// <param name="X">Left edge.</param>
/// <param name="Y">Top edge.</param>
/// <param name="W">Width; negative when dragged backwards.</param>
/// <param name="H">Height; negative when dragged backwards.</param>
internal readonly record struct SnipRect(double X, double Y, double W, double H);

/// <summary>A rectangle in physical image pixels.</summary>
/// <param name="X">Left edge.</param>
/// <param name="Y">Top edge.</param>
/// <param name="W">Width.</param>
/// <param name="H">Height.</param>
internal readonly record struct SnipPixelRect(int X, int Y, int W, int H);

/// <summary>Sizes of the snip overlay and its card, from <c>apps/desktop/src/snip/snip.css</c> (device-independent pixels).</summary>
internal static class SnipLook
{
    /// <summary>Card width (<c>--snip-card-w</c>).</summary>
    public const double CardWidth = 520;

    /// <summary>An AI card's width: the original and the answer side by side (<c>.snip-card--ai</c>).</summary>
    public const double AiCardWidth = CardWidth * 1.6;

    /// <summary>Gap between the selection and its card.</summary>
    public const double CardGap = 8;

    /// <summary>Opacity of the background tint while selecting (<c>--snip-scrim</c>).</summary>
    public const double Scrim = 0.42;

    /// <summary>Opacity of the background tint behind a card.</summary>
    public const double ScrimCard = 0.22;

    /// <summary>Width of the selection's accent outline.</summary>
    public const double Outline = 1.5;

    /// <summary>Width of the loupe's middle-cell outline.</summary>
    public const double MidOutline = 2;

    /// <summary>Room a size label needs above the selection; closer to the top it moves inside.</summary>
    public const double LabelRoom = 24;

    /// <summary>Loupe cells per side.</summary>
    public const int LoupeCells = 9;

    /// <summary>Loupe cell size.</summary>
    public const double LoupeCell = 16;

    /// <summary>Loupe box width: nine cells and padding.</summary>
    public const double LoupeWidth = 160;

    /// <summary>Loupe box height: the cells, padding and the hex line.</summary>
    public const double LoupeHeight = 184;

    /// <summary>Gap between the pointer and the loupe.</summary>
    public const double LoupeGap = 24;

    /// <summary>Milliseconds a toast card stays up.</summary>
    public const int ToastMs = 1500;
}

/// <summary>
/// Selection geometry with no UI types (<c>crates/snip/src/geometry.rs</c> and <c>apps/desktop/src/snip/geometry.ts</c>). The overlay
/// works in logical pixels; the capture is in physical pixels, <c>scale</c> of them per logical pixel (2 on a HiDPI screen at 200%).
/// </summary>
internal static class SnipGeometry
{
    /// <summary>Smallest selection side that counts as a selection, in logical and in physical pixels.</summary>
    public const double MinSide = 4;

    /// <summary>Arrow-key step.</summary>
    public const double Step = 8;

    /// <summary>Arrow-key step with Ctrl.</summary>
    public const double StepFine = 1;

    /// <summary>The loupe's box: nine cells, padding and the hex line.</summary>
    public static SnipSize LoupeBox { get; } = new(SnipLook.LoupeWidth, SnipLook.LoupeHeight);

    /// <summary>
    /// Maps <paramref name="sel"/> (logical, from the captured monitor's top-left) to a pixel rectangle of an image of
    /// <paramref name="width"/> by <paramref name="height"/> pixels, clamped to the image. Null when <paramref name="scale"/> is invalid or
    /// either side is under 4 pixels.
    /// </summary>
    public static SnipPixelRect? SelectionToPixels(SnipRect sel, double scale, int width, int height)
    {
        if (!double.IsFinite(scale) || scale <= 0)
        {
            return null;
        }

        double Edge(double v, double most) => Clamp(Math.Round(v * scale, MidpointRounding.AwayFromZero), 0, most);
        var (xa, xb) = (Edge(sel.X, width), Edge(sel.X + sel.W, width));
        var (ya, yb) = (Edge(sel.Y, height), Edge(sel.Y + sel.H, height));
        var (x0, x1) = (Math.Min(xa, xb), Math.Max(xa, xb));
        var (y0, y1) = (Math.Min(ya, yb), Math.Max(ya, yb));
        return x1 - x0 >= MinSide && y1 - y0 >= MinSide ? new SnipPixelRect((int)x0, (int)y0, (int)(x1 - x0), (int)(y1 - y0)) : null;
    }

    /// <summary>The image pixel under a point; null off the image's top or left edge.</summary>
    public static (int X, int Y)? PixelAt(SnipPoint point, double scale)
    {
        var (px, py) = (Math.Floor(point.X * scale), Math.Floor(point.Y * scale));
        return px >= 0 && py >= 0 && double.IsFinite(px) && double.IsFinite(py) && px <= int.MaxValue && py <= int.MaxValue ? ((int)px, (int)py) : null;
    }

    /// <summary>True when both sides reach <see cref="MinSide"/>.</summary>
    public static bool IsUsable(SnipRect r) => r.W >= MinSide && r.H >= MinSide;

    /// <summary><paramref name="p"/> kept on the screen.</summary>
    public static SnipPoint ClampPoint(SnipPoint p, SnipSize screen) => new(Clamp(p.X, 0, screen.W - 1), Clamp(p.Y, 0, screen.H - 1));

    /// <summary>The rectangle between a drag's anchor and its current point, both kept on the screen.</summary>
    public static SnipRect RectBetween(SnipPoint a, SnipPoint b, SnipSize screen)
    {
        var p = ClampPoint(a, screen);
        var q = ClampPoint(b, screen);
        return new SnipRect(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y), Math.Abs(p.X - q.X), Math.Abs(p.Y - q.Y));
    }

    /// <summary>A rectangle of <paramref name="share"/> of each side, centred: what Enter snips with no drag.</summary>
    public static SnipRect Centred(SnipSize screen, double share = 0.5)
    {
        var w = Round(screen.W * share);
        var h = Round(screen.H * share);
        return new SnipRect(Round((screen.W - w) / 2), Round((screen.H - h) / 2), w, h);
    }

    /// <summary>Moves the rectangle by (<paramref name="dx"/>, <paramref name="dy"/>), keeping it whole on the screen.</summary>
    public static SnipRect Moved(SnipRect r, double dx, double dy, SnipSize screen) =>
        r with { X = Clamp(r.X + dx, 0, screen.W - r.W), Y = Clamp(r.Y + dy, 0, screen.H - r.H) };

    /// <summary>Grows or shrinks the right and bottom edges, between <see cref="MinSide"/> and the screen edge.</summary>
    public static SnipRect Resized(SnipRect r, double dw, double dh, SnipSize screen) =>
        r with { W = Clamp(r.W + dw, MinSide, screen.W - r.X), H = Clamp(r.H + dh, MinSide, screen.H - r.Y) };

    /// <summary>
    /// Where a card of <paramref name="card"/> size goes: below the selection when it fits, else above, left edge aligned and clamped to the
    /// screen (<c>result_position</c> of geometry.rs with the monitor at the origin).
    /// </summary>
    public static SnipPoint CardPosition(SnipRect sel, SnipSize card, SnipSize screen)
    {
        var x = Math.Max(Math.Min(sel.X, screen.W - card.W), 0);
        var below = sel.Y + sel.H + SnipLook.CardGap;
        var y = below + card.H <= screen.H ? below : Math.Max(sel.Y - card.H - SnipLook.CardGap, 0);
        return new SnipPoint(x, y);
    }

    /// <summary>The loupe's top-left: beside the pointer, flipped to the other side near the right and bottom edges.</summary>
    public static SnipPoint LoupePosition(SnipPoint p, SnipSize screen) =>
        new(Beside(p.X, LoupeBox.W, screen.W), Beside(p.Y, LoupeBox.H, screen.H));

    /// <summary>
    /// The window frames (desktop pixels, front first) as overlay rectangles over a capture of <paramref name="width"/> by
    /// <paramref name="height"/> pixels at <paramref name="origin"/>: each clipped to the capture, in logical pixels; frames wholly off it
    /// are dropped, so a window on another monitor never shows.
    /// </summary>
    public static List<SnipRect> WindowsOnScreen(IReadOnlyList<SnipPixelRect> frames, (int X, int Y) origin, int width, int height, double scale)
    {
        List<SnipRect> windows = [];
        if (!double.IsFinite(scale) || scale <= 0)
        {
            return windows;
        }

        foreach (var f in frames)
        {
            var (x0, y0) = (Math.Max(f.X - origin.X, 0), Math.Max(f.Y - origin.Y, 0));
            var (x1, y1) = (Math.Min(f.X + f.W - origin.X, width), Math.Min(f.Y + f.H - origin.Y, height));
            if (x1 - x0 >= MinSide && y1 - y0 >= MinSide)
            {
                windows.Add(new SnipRect(x0 / scale, y0 / scale, (x1 - x0) / scale, (y1 - y0) / scale));
            }
        }

        return windows;
    }

    /// <summary>The index of the first (front-most) window holding <paramref name="p"/>, or null (<c>windowAt</c> of geometry.ts).</summary>
    public static int? WindowAt(IReadOnlyList<SnipRect> windows, SnipPoint p)
    {
        for (var i = 0; i < windows.Count; i++)
        {
            var r = windows[i];
            if (p.X >= r.X && p.X < r.X + r.W && p.Y >= r.Y && p.Y < r.Y + r.H)
            {
                return i;
            }
        }

        return null;
    }

    // Math.Clamp throws when the bounds cross (a selection wider than the screen); this returns the high bound, as min(max()) does in the Mac port.
    private static double Clamp(double v, double lo, double hi) => Math.Min(Math.Max(v, lo), hi);

    private static double Round(double v) => Math.Round(v, MidpointRounding.AwayFromZero);

    private static double Beside(double v, double size, double most) =>
        Math.Max(v + SnipLook.LoupeGap + size > most ? v - SnipLook.LoupeGap - size : v + SnipLook.LoupeGap, 0);
}
