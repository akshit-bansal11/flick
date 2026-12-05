namespace Flick.Platform;

/// <summary>
/// Finds the PNG file for an <c>Icon</c> value: an absolute path, or a name looked up in the hicolor theme and then in <c>pixmaps</c>,
/// taking the size nearest the one asked for (the larger on a tie). SVG-only icons give null, and the row shows the generic app glyph.
/// </summary>
internal static class IconLookup
{
    /// <summary>The PNG for <paramref name="icon"/> near <paramref name="size"/> pixels, or null. A name that is a path is refused.</summary>
    public static string? Find(string icon, int size, IReadOnlyList<string> dataDirs)
    {
        if (icon.Length == 0)
        {
            return null;
        }

        if (Path.IsPathRooted(icon))
        {
            return icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && File.Exists(icon) ? icon : null;
        }

        if (icon.Contains('/', StringComparison.Ordinal) || icon.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        // Old entries write Icon=foo.png; the lookup adds the extension itself.
        var name = icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? icon[..^4] : icon;
        string? best = null;
        var bestGap = int.MaxValue;
        var bestSize = 0;
        foreach (var dir in dataDirs)
        {
            foreach (var (pixels, folder) in Sizes(Path.Combine(dir, "icons", "hicolor")))
            {
                var file = Path.Combine(folder, "apps", name + ".png");
                var gap = Math.Abs(pixels - size);
                if ((gap < bestGap || (gap == bestGap && pixels > bestSize)) && File.Exists(file))
                {
                    best = file;
                    bestGap = gap;
                    bestSize = pixels;
                }
            }
        }

        if (best is not null)
        {
            return best;
        }

        return dataDirs.Select(dir => Path.Combine(dir, "pixmaps", name + ".png")).FirstOrDefault(File.Exists);
    }

    /// <summary>The theme's size folders (<c>48x48</c>) with their pixel size.</summary>
    private static List<(int Pixels, string Folder)> Sizes(string theme)
    {
        List<(int, string)> found = [];
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(theme))
            {
                var x = Path.GetFileName(folder).Split('x');
                if (x.Length == 2 && int.TryParse(x[0], out var pixels) && x[0] == x[1])
                {
                    found.Add((pixels, folder));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        return found;
    }
}
