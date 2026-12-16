using System.Globalization;

namespace Flick;

/// <summary>A colour picked from the snip, in the three notations designers paste (<c>apps/desktop/src/snip/colour.ts</c>).</summary>
/// <param name="R">Red, 0 to 255.</param>
/// <param name="G">Green, 0 to 255.</param>
/// <param name="B">Blue, 0 to 255.</param>
internal readonly record struct SnipColour(byte R, byte G, byte B)
{
    /// <summary>Upper-case <c>#RRGGBB</c>, as the Windows shell writes it.</summary>
    public string Hex => string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}");

    /// <summary><c>rgb(r, g, b)</c>.</summary>
    public string RgbText => string.Create(CultureInfo.InvariantCulture, $"rgb({R}, {G}, {B})");

    /// <summary>A CSS <c>oklch(L C H)</c> string (Ottosson's OKLab, H in degrees), rounded as the Windows card rounds it.</summary>
    public string OklchText
    {
        get
        {
            static double Linear(byte c)
            {
                var v = c / 255.0;
                return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }

            var (lr, lg, lb) = (Linear(R), Linear(G), Linear(B));
            var l = Math.Cbrt((0.4122214708 * lr) + (0.5363325363 * lg) + (0.0514459929 * lb));
            var m = Math.Cbrt((0.2119034982 * lr) + (0.6806995451 * lg) + (0.1073969566 * lb));
            var s = Math.Cbrt((0.0883024619 * lr) + (0.2817188376 * lg) + (0.6299787005 * lb));
            var lightness = (0.2104542553 * l) + (0.793617785 * m) - (0.0040720468 * s);
            var a = (1.9779984951 * l) - (2.428592205 * m) + (0.4505937099 * s);
            var b = (0.0259040371 * l) + (0.7827717662 * m) - (0.808675766 * s);
            var chroma = Math.Sqrt((a * a) + (b * b));
            var degrees = Math.Atan2(b, a) * 180 / Math.PI;
            var hue = chroma < 0.0004 ? 0 : (degrees + 360) % 360;
            return $"oklch({Short(lightness, 3)} {Short(chroma, 3)} {Short(hue, 1)})";
        }
    }

    /// <summary>The text Copy colour writes in <paramref name="format"/> (<c>colour_format</c>: hex, rgb or oklch; anything else is hex).</summary>
    public string Text(string format) => format switch
    {
        "rgb" => RgbText,
        "oklch" => OklchText,
        _ => Hex,
    };

    /// <summary><paramref name="v"/> rounded to <paramref name="digits"/> places and printed without trailing zeros, as <c>Number(v.toFixed(digits))</c> prints.</summary>
    internal static string Short(double v, int digits)
    {
        var rounded = Math.Round(v, digits, MidpointRounding.AwayFromZero);
        return rounded == 0 ? "0" : rounded.ToString("0." + new string('#', digits), CultureInfo.InvariantCulture);
    }
}

/// <summary>Pixel checks the snip flow needs, on RGBA bytes (<c>crates/snip/src/imaging.rs</c>).</summary>
internal static class SnipPixels
{
    /// <summary>Long edge the vision APIs accept without resizing on the server.</summary>
    public const int ApiMaxEdge = 1568;

    /// <summary>
    /// True when nearly every pixel is black, which is what protected (DRM) video looks like in a capture. <paramref name="rgba"/> holds 4
    /// bytes a pixel; the caller samples it down to about 100 by 100 first.
    /// </summary>
    // ponytail: a black terminal with a few words can trip it, so the card offers "Send anyway".
    public static bool IsMostlyBlack(ReadOnlySpan<byte> rgba)
    {
        var total = rgba.Length / 4;
        var dark = 0;
        for (var at = 0; at < total * 4; at += 4)
        {
            if (rgba[at] + rgba[at + 1] + rgba[at + 2] <= 24)
            {
                dark++;
            }
        }

        return total > 0 && dark >= total * 0.99;
    }

    /// <summary>
    /// The size an image of <paramref name="width"/> by <paramref name="height"/> is sent at: unchanged when its long edge fits
    /// <paramref name="maxEdge"/>, else scaled so it does (<c>fit_long_edge</c>).
    /// </summary>
    public static (int Width, int Height) FitLongEdge(int width, int height, int maxEdge)
    {
        var longEdge = Math.Max(width, height);
        if (longEdge <= maxEdge)
        {
            return (width, height);
        }

        var scale = (double)maxEdge / longEdge;
        return (Math.Max(1, (int)Math.Round(width * scale, MidpointRounding.AwayFromZero)), Math.Max(1, (int)Math.Round(height * scale, MidpointRounding.AwayFromZero)));
    }

    /// <summary>The colour of pixel <paramref name="index"/> of <paramref name="rgba"/>.</summary>
    public static SnipColour At(ReadOnlySpan<byte> rgba, int index) => new(rgba[index * 4], rgba[(index * 4) + 1], rgba[(index * 4) + 2]);
}
