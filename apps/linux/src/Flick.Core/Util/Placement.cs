namespace Flick;

/// <summary>Where the bar goes on a screen. Pure, in pixels, so it can be tested without a display.</summary>
internal static class Placement
{
    /// <summary>
    /// The top-left of a bar <paramref name="widthDip"/> wide, centred horizontally in the work area at
    /// (<paramref name="workX"/>, <paramref name="workY"/>) of <paramref name="workWidth"/> by <paramref name="workHeight"/> pixels,
    /// a fifth of the way down. Never left of the work area, whatever the scale.
    /// </summary>
    public static (int X, int Y) Top(int workX, int workY, int workWidth, int workHeight, double scale, double widthDip)
    {
        var width = (int)Math.Round(widthDip * scale, MidpointRounding.AwayFromZero);
        var x = workX + Math.Max(0, (workWidth - width) / 2);
        return (x, workY + (workHeight / 5));
    }
}
