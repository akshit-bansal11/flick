using System.Globalization;

namespace Flick;

/// <summary>Save PNG: where a snip goes, <c>$XDG_PICTURES_DIR/Flick/snip-YYYYMMDD-HHMMSS[-N].png</c>, never over an older file.</summary>
internal static class SnipSave
{
    /// <summary>The folder under Pictures that holds saved snips.</summary>
    public const string Folder = "Flick";

    /// <summary>The first free path in <paramref name="folder"/> for a snip taken at <paramref name="now"/>; <paramref name="exists"/> tells which are taken.</summary>
    public static string PathFor(string folder, DateTime now, Func<string, bool> exists)
    {
        var stem = "snip-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(folder, stem + ".png");
        for (var n = 2; exists(path); n++)
        {
            path = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{stem}-{n}.png"));
        }

        return path;
    }
}
