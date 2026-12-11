using System.Globalization;

namespace Flick.Theme;

/// <summary>An opaque sRGB colour.</summary>
internal readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>White, a lift pole.</summary>
    public static Rgb White { get; } = new(255, 255, 255);

    /// <summary>Black, a lift pole.</summary>
    public static Rgb Black { get; } = new(0, 0, 0);
}

/// <summary>sRGB colour math: parsing, WCAG contrast, mixing and contrast lift. Port of <c>theme/color.rs</c>.</summary>
internal static class Colors
{
    /// <summary>Parses <c>#rgb</c> or <c>#rrggbb</c> (case-insensitive). Anything else is null.</summary>
    public static Rgb? ParseHex(string text) => Bytes(text) is [var r, var g, var b] ? new Rgb(r, g, b) : null;

    /// <summary>
    /// Parses <c>oklch(L C H)</c>: L is 0..1 or a percentage, C is at least 0, H is degrees. Out-of-gamut colours are clamped per
    /// channel to sRGB. Anything else is null.
    /// </summary>
    public static Rgb? ParseOklch(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("oklch(", StringComparison.Ordinal) || !trimmed.EndsWith(')'))
        {
            return null;
        }

        var parts = trimmed["oklch(".Length..^1].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || Number(parts[1]) is not { } c || Number(parts[2]) is not { } hueDegrees)
        {
            return null;
        }

        var lightness = parts[0].EndsWith('%') ? Number(parts[0][..^1]) / 100.0 : Number(parts[0]);
        if (lightness is not { } l || l is < 0.0 or > 1.0 || c < 0.0)
        {
            return null;
        }

        var h = hueDegrees * (Math.PI / 180.0);
        var a = c * Math.Cos(h);
        var b = c * Math.Sin(h);
        var x = Cube(l + (0.3963377774 * a) + (0.2158037573 * b));
        var y = Cube(l - (0.1055613458 * a) - (0.0638541728 * b));
        var z = Cube(l - (0.0894841775 * a) - (1.2914855480 * b));
        return new Rgb(
            Channel((4.0767416621 * x) - (3.3077115913 * y) + (0.2309699292 * z)),
            Channel((-1.2684380046 * x) + (2.6097574011 * y) - (0.3413193965 * z)),
            Channel((-0.0041960863 * x) - (0.7034186147 * y) + (1.7076147010 * z)));
    }

    /// <summary>Parses a seed colour: <c>#rgb</c>, <c>#rrggbb</c> or <c>oklch(L C H)</c>.</summary>
    public static Rgb? Parse(string text) => ParseHex(text) ?? ParseOklch(text);

    /// <summary>Formats as lowercase <c>#rrggbb</c>.</summary>
    public static string ToHex(Rgb c) => string.Create(CultureInfo.InvariantCulture, $"#{c.R:x2}{c.G:x2}{c.B:x2}");

    /// <summary>WCAG relative luminance (sRGB, 0.04045 break).</summary>
    public static double Luminance(Rgb c) => (0.2126 * Linear(c.R)) + (0.7152 * Linear(c.G)) + (0.0722 * Linear(c.B));

    /// <summary>WCAG contrast ratio, 1.0 to 21.0, symmetric.</summary>
    public static double Ratio(Rgb a, Rgb b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>Linear mix in sRGB space: <paramref name="t"/> 0 gives <paramref name="a"/>, 1 gives <paramref name="b"/>.</summary>
    public static Rgb Mix(Rgb a, Rgb b, double t) => new(Lerp(a.R, b.R, t), Lerp(a.G, b.G, t), Lerp(a.B, b.B, t));

    /// <summary>Lowest contrast ratio of <paramref name="c"/> over all <paramref name="backgrounds"/>.</summary>
    public static double MinRatio(Rgb c, IReadOnlyList<Rgb> backgrounds) =>
        backgrounds.Select(b => Ratio(c, b)).Aggregate(double.PositiveInfinity, Math.Min);

    /// <summary>
    /// Raises <paramref name="fg"/> to <paramref name="target"/> contrast on every background, in 4% steps toward the pole (white or
    /// black) that contrasts better with them. Returns the pole when the target is unreachable. The pole is chosen by comparing the
    /// actual ratios, not by the background's luminance.
    /// </summary>
    public static Rgb Lift(Rgb fg, IReadOnlyList<Rgb> backgrounds, double target)
    {
        if (MinRatio(fg, backgrounds) >= target)
        {
            return fg;
        }

        var pole = MinRatio(Rgb.White, backgrounds) >= MinRatio(Rgb.Black, backgrounds) ? Rgb.White : Rgb.Black;
        for (var i = 1; i <= 25; i++)
        {
            var candidate = Mix(fg, pole, i * 0.04);
            if (MinRatio(candidate, backgrounds) >= target)
            {
                return candidate;
            }
        }

        return pole;
    }

    private static double? Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    private static double Cube(double v) => v * v * v;

    private static byte Channel(double linear)
    {
        var v = Math.Clamp(linear, 0.0, 1.0);
        var gamma = v <= 0.0031308 ? v * 12.92 : (1.055 * Math.Pow(v, 1.0 / 2.4)) - 0.055;
        return (byte)Math.Round(gamma * 255.0, MidpointRounding.AwayFromZero);
    }

    private static double Linear(byte value)
    {
        var v = value / 255.0;
        return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    private static byte Lerp(byte a, byte b, double t) =>
        (byte)Math.Clamp(Math.Round(a + ((b - a) * t), MidpointRounding.AwayFromZero), 0, 255);

    /// <summary>Decodes <c>#rgb</c> (doubled nibbles) or <c>#rrggbb</c> into three bytes; null otherwise.</summary>
    private static byte[]? Bytes(string text)
    {
        if (!text.StartsWith('#'))
        {
            return null;
        }

        var digits = text[1..];
        if (digits.Length is not (3 or 6) || !digits.All(Uri.IsHexDigit))
        {
            return null;
        }

        return digits.Length == 3
            ? [.. digits.Select(d => (byte)(Hex(d) * 17))]
            : [.. Enumerable.Range(0, 3).Select(i => (byte)((Hex(digits[2 * i]) * 16) + Hex(digits[(2 * i) + 1])))];
    }

    private static int Hex(char digit) => Uri.FromHex(digit);
}
