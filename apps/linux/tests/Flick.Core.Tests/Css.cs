using System.Globalization;

namespace Flick;

/// <summary>Reads one custom property out of a stylesheet: the first <c>--l-name: value;</c> after a marker, with no CSS parser.</summary>
internal static class Css
{
    /// <summary>The raw value of <c>--l-<paramref name="name"/></c>, the first one at or after <paramref name="after"/> (or the file's start).</summary>
    public static string Raw(string css, string name, string? after = null)
    {
        var start = after is null ? 0 : css.IndexOf(after, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{after} not found");
        var key = "--l-" + name + ":";
        var at = css.IndexOf(key, start, StringComparison.Ordinal);
        Assert.True(at >= 0, $"{key} not found");
        var end = css.IndexOf(';', at);
        return css[(at + key.Length)..end].Trim();
    }

    /// <summary>A pixel or millisecond value as a number: <c>34px</c> and <c>120ms</c> read as 34 and 120.</summary>
    public static double Number(string css, string name)
    {
        var raw = Raw(css, name);
        var digits = raw.TrimEnd('p', 'x', 'm', 's');
        return double.Parse(digits, NumberStyles.Float, CultureInfo.InvariantCulture);
    }
}
