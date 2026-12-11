using System.Text;

namespace Flick;

/// <summary>A folder tree to index.</summary>
/// <param name="Id">Id of the root, in order.</param>
/// <param name="Path">Absolute folder path.</param>
/// <param name="Label">Display label.</param>
internal sealed record FileRoot(byte Id, string Path, string Label);

/// <summary>Which folders Find indexes: the user's own folders by <c>user-dirs.dirs</c>, plus the extra roots of the config.</summary>
internal static class FindRoots
{
    private static readonly string[] HomeSpellings = ["~", "${HOME}", "$HOME"];

    // The key of each folder name in user-dirs.dirs (XDG_<KEY>_DIR).
    private static readonly Dictionary<string, string> UserDirKeys = new(StringComparer.Ordinal)
    {
        ["Desktop"] = "DESKTOP",
        ["Documents"] = "DOCUMENTS",
        ["Downloads"] = "DOWNLOAD",
        ["Pictures"] = "PICTURES",
        ["Videos"] = "VIDEOS",
        ["Music"] = "MUSIC",
    };

    /// <summary>
    /// The folders of <c>user-dirs.dirs</c> (<c>XDG_DOWNLOAD_DIR="$HOME/Downloads"</c>) as key to absolute path: <c>DOWNLOAD</c> to
    /// <c>/home/me/Downloads</c>. Comments, lines of another shape, paths that are not absolute and paths that are <paramref name="home"/>
    /// itself (the spec's way of switching a folder off) are left out.
    /// </summary>
    public static Dictionary<string, string> ParseUserDirs(string text, string home)
    {
        Dictionary<string, string> dirs = new(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (!line.StartsWith("XDG_", StringComparison.Ordinal) || equals < 0)
            {
                continue;
            }

            var name = line[..equals].TrimEnd();
            if (!name.EndsWith("_DIR", StringComparison.Ordinal) || name.Length <= "XDG__DIR".Length)
            {
                continue;
            }

            var value = Unquote(line[(equals + 1)..].Trim());
            if (value is null || Expand(value, home) is not { } path || path == home.TrimEnd('/'))
            {
                continue;
            }

            dirs[name["XDG_".Length..^"_DIR".Length]] = path;
        }

        return dirs;
    }

    /// <summary>
    /// The folders of <paramref name="mode"/>, in order: each name of <c>roots</c> (a known folder name resolved through
    /// <paramref name="userDirs"/>, else under <paramref name="home"/>; an absolute path as it is), then <c>extra_roots</c> (<c>~</c> and
    /// <c>$HOME</c> expand). Folders that do not exist, repeats and folders inside an earlier root are dropped; ids follow the order and
    /// roots past 255 are dropped. Mounted drives are not roots on Linux.
    /// </summary>
    public static List<FileRoot> Resolve(FindModeConfig mode, string home, IReadOnlyDictionary<string, string> userDirs)
    {
        List<(string Path, string Label)> wanted = [];
        foreach (var name in mode.Roots)
        {
            if (name.StartsWith('/'))
            {
                wanted.Add((name.TrimEnd('/'), Path.GetFileName(name.TrimEnd('/'))));
            }
            else
            {
                wanted.Add((KnownFolder(name, home, userDirs), name));
            }
        }

        foreach (var extra in mode.ExtraRoots)
        {
            if (Expand(extra, home) is { } path)
            {
                wanted.Add((path, Path.GetFileName(path)));
            }
        }

        List<FileRoot> roots = [];
        foreach (var (path, label) in wanted)
        {
            if (roots.Count >= 256 || !Directory.Exists(path) || roots.Any(r => path == r.Path || path.StartsWith(r.Path + "/", StringComparison.Ordinal)))
            {
                continue;
            }

            roots.Add(new FileRoot((byte)roots.Count, path, label));
        }

        return roots;
    }

    /// <summary>The folder of a folder name such as <c>Downloads</c>: its <c>user-dirs.dirs</c> entry, else that name under <paramref name="home"/>.</summary>
    internal static string KnownFolder(string name, string home, IReadOnlyDictionary<string, string> userDirs) =>
        UserDirKeys.TryGetValue(name, out var key) && userDirs.TryGetValue(key, out var known) ? known : Path.Combine(home, name);

    /// <summary>
    /// An absolute path from a user entry: a leading <c>~</c>, <c>$HOME</c> or <c>${HOME}</c> becomes <paramref name="home"/>. Null when
    /// it is not absolute afterwards or holds a <c>..</c> segment.
    /// </summary>
    internal static string? Expand(string entry, string home)
    {
        var text = entry.Trim();
        foreach (var prefix in HomeSpellings)
        {
            if (text == prefix || text.StartsWith(prefix + "/", StringComparison.Ordinal))
            {
                text = home.TrimEnd('/') + text[prefix.Length..];
                break;
            }
        }

        if (!text.StartsWith('/') || text.Split('/').Contains(".."))
        {
            return null;
        }

        return text.Length > 1 ? text.TrimEnd('/') : text;
    }

    // The text between the double quotes of a user-dirs.dirs value, with its backslash escapes undone; null when it is not quoted.
    private static string? Unquote(string value)
    {
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"')
        {
            return null;
        }

        StringBuilder text = new();
        for (var i = 1; i < value.Length - 1; i++)
        {
            text.Append(value[i] == '\\' && i + 1 < value.Length - 1 ? value[++i] : value[i]);
        }

        return text.ToString();
    }
}
